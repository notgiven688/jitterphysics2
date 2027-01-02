/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Jitter2.Collision.Shapes;
using Jitter2.DataStructures;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using Jitter2.Parallelization;

namespace Jitter2.Collision;

public partial class TriangleEdgeCollisionFilter
{
    // Different worlds can step concurrently even when sharing this filter.
    private readonly ConditionalWeakTable<World, Collection> collections = new();

    void INarrowPhaseCollector.Begin(World world, IParallelExecutor? executor) =>
        collections.GetOrCreateValue(world).Begin(this, executor, world.DynamicTree.HashSetInfo.Count);

    void INarrowPhaseCollector.Flush(World world)
    {
        if (collections.TryGetValue(world, out var collection)) collection.Flush();
    }

    void INarrowPhaseCollector.Reset(World world) => collections.Remove(world);

    // Jitter visits triangles in parallel. Gather hits for each opposing shape
    // in the same bucket.
    private sealed class Collection
    {
        // Writers reserve slots independently. Only a resize needs exclusive access.
        private readonly ReaderWriterLock resizeLock = new();
        private readonly List<Bucket> buckets = [];
        private readonly Action<int> resolve;
        private IParallelExecutor? executor;
        private int bucketCount;
        public TriangleEdgeCollisionFilter? Filter { get; private set; }

        public Collection() => resolve = Resolve;

        public void Begin(TriangleEdgeCollisionFilter filter, IParallelExecutor? executor, int pairCount)
        {
            this.executor = executor;
            // An odd count distributes IDs even when shapes and bodies are created in pairs.
            int workers = Math.Min(executor?.ThreadCount ?? 0, pairCount);
            bucketCount = 2 * workers + 1;
            while (buckets.Count < bucketCount) buckets.Add(new Bucket(resizeLock));
            Filter = filter;
        }

        public void Add(in TriangleHit hit)
        {
            if (bucketCount == 1) buckets[0].Hits.Add(hit);
            else buckets[(int)(hit.Other.ShapeId % (ulong)bucketCount)].Hits.ConcurrentAdd(hit);
        }

        public void Flush()
        {
            int count = 0;
            for (int i = 0; i < bucketCount; i++) count += buckets[i].Hits.Count;

            if (executor != null && bucketCount > 1 && count >= 64)
                executor.DispatchJobs(bucketCount, resolve);
            else
                for (int i = 0; i < bucketCount; i++) Resolve(i);

            executor = null;
            Filter = null;
        }

        private void Resolve(int index)
        {
            var bucket = buckets[index];
            bucket.Resolve(Filter!);
            bucket.Hits.AsSpan().Clear();
            bucket.Hits.Clear();
        }
    }

    // Keep the caller's shape order for refinement, registration and direct filter calls.
    private struct TriangleHit(TriangleShape triangle, RigidBodyShape other, bool reverse,
        JVector pointA, JVector pointB, JVector normal, Real depth) : IComparable<TriangleHit>
    {
        public readonly TriangleShape Triangle = triangle;
        public readonly RigidBodyShape Other = other;
        public JVector PointA = pointA, PointB = pointB, Normal = normal;
        public Real Depth = depth;
        public readonly bool Reverse = reverse;
        public bool Registered;

        private readonly RigidBodyShape ShapeA => Reverse ? Other : Triangle;
        private readonly RigidBodyShape ShapeB => Reverse ? Triangle : Other;
        private readonly World World => Triangle.RigidBody.World;
        public readonly JVector FaceNormal => Triangle.Mesh.Indices[Triangle.Index].Normal;

        public readonly JVector LocalNormal(in JQuaternion frame) =>
            JVector.ConjugatedTransform(Reverse ? -Normal : Normal, frame);

        public readonly JVector LocalPoint()
        {
            ref var body = ref Triangle.RigidBody.Data;
            return JVector.ConjugatedTransform((Reverse ? PointB : PointA) - body.Position, body.Orientation);
        }

        public bool Refine()
        {
            ref var a = ref ShapeA.RigidBody.Data;
            ref var b = ref ShapeB.RigidBody.Data;
            return NarrowPhase.MprEpa(ShapeA, ShapeB, a.Orientation, b.Orientation, a.Position, b.Position,
                out PointA, out PointB, out Normal, out Depth, epaThreshold: 0);
        }

        public void Apply(in LocalContact support)
        {
            ref var body = ref Triangle.RigidBody.Data;
            Depth = support.Depth;
            Normal = JVector.Transform(Reverse ? -support.Normal : support.Normal, body.Orientation);
            PointA = body.Position + JVector.Transform(Reverse ? support.OtherPoint : support.MeshPoint, body.Orientation);
            PointB = body.Position + JVector.Transform(Reverse ? support.MeshPoint : support.OtherPoint, body.Orientation);
        }

        public void Register()
        {
            World.RegisterDetectedContact(ShapeA, ShapeB, PointA, PointB, Normal);
            Registered = true;
        }

        public void Register(in LocalContact support)
        {
            if (!support.Valid) return;
            Apply(support);
            Register();
        }

        // A shallow edge hit can look like a face hit. Only register a face if the
        // opposing feature overlaps the finite triangle.
        public void RegisterFace(in IncidentShape local)
        {
            Span<JVector> face = stackalloc JVector[3];
            GetFace(face);
            if (!World.EnableAuxiliaryContactPoints)
            {
                Register(local.FaceContact(face, FaceNormal));
                return;
            }

            CollisionManifold manifold = default;
            local.BuildFace(face, FaceNormal, Reverse, ref manifold);
            if (manifold.Count == 0) return;

            // The clipped points already form the manifold. Transform them only once.
            ref var body = ref Triangle.RigidBody.Data;
            Normal = JVector.Transform(Reverse ? -FaceNormal : FaceNormal, body.Orientation);
            for (int i = 0; i < manifold.Count; i++)
            {
                manifold.ManifoldA[i] = body.Position + JVector.Transform(manifold.ManifoldA[i], body.Orientation);
                manifold.ManifoldB[i] = body.Position + JVector.Transform(manifold.ManifoldB[i], body.Orientation);
            }
            World.RegisterContact(ShapeA.ShapeId, ShapeB.ShapeId, ShapeA.RigidBody, ShapeB.RigidBody, Normal, ref manifold);
            Registered = true;
        }

        public readonly void GetFace(Span<JVector> face) => CopyFace(Triangle.Mesh, Triangle.Index, face);

        // Classify the original witness before a correction can move it.
        public readonly int WitnessEdge(ReadOnlySpan<JVector> face, out int corner) =>
            FindEdge(face, LocalPoint(), Real.PositiveInfinity, (Real)1e-4, out corner);

        public readonly LocalContact ClipFace(in IncidentShape local, ReadOnlySpan<JVector> face, int origin = 0) =>
            JVector.Dot(local.Center - face[origin], FaceNormal) >= 0 ? local.FaceContact(face, FaceNormal) : default;

        public readonly int CompareTo(TriangleHit other)
        {
            int order = Other.ShapeId.CompareTo(other.Other.ShapeId);
            if (order != 0) return order;
            order = Triangle.RigidBody.RigidBodyId.CompareTo(other.Triangle.RigidBody.RigidBodyId);
            if (order != 0) return order;
            // Registered faces come first. Sort only unresolved hits by depth.
            if (Registered != other.Registered) return Registered ? -1 : 1;
            if (!Registered && Depth != other.Depth) return other.Depth.CompareTo(Depth);
            order = Triangle.Index.CompareTo(other.Triangle.Index);
            return order != 0 ? order : Triangle.ShapeId.CompareTo(other.Triangle.ShapeId);
        }
    }

    // A possible exit from a deeply embedded shape may lead into a third
    // chunk that has no hit of its own. Only query the tree for a shorter exit.
    private static bool ContinuesAcrossChunks(RigidBody body, TriangleMesh mesh, in JVector start,
        in JVector end, in JVector normal)
    {
        var midpoint = body.Position + JVector.Transform((start + end) * (Real)0.5, body.Orientation);
        var query = new ChunkNeighbor(body, mesh, start, end, normal);
        body.World.DynamicTree.Query(ref query, new JBoundingBox(midpoint, midpoint));
        return query.Found;
    }

    private struct ChunkNeighbor(RigidBody body, TriangleMesh mesh, JVector start, JVector end, JVector normal)
        : ISink<IDynamicTreeProxy>
    {
        public bool Found;

        public void Add(in IDynamicTreeProxy item)
        {
            if (Found || item is not TriangleShape shape || shape.RigidBody != body || shape.Mesh == mesh) return;
            ref readonly var triangle = ref shape.Mesh.Indices[shape.Index];
            if ((triangle.Normal - normal).LengthSquared() > Epsilon * Epsilon) return;
            var vertices = shape.Mesh.Vertices;
            for (int i = 0; i < 3; i++)
            {
                if (vertices[triangle.Vertex(i)] != end || vertices[triangle.Vertex((i + 1) % 3)] != start) continue;
                Found = true;
                return;
            }
        }
    }

    // For face-first processing and vertex matching across meshes, see
    // Pierre Terdiman, "Contact generation for meshes", v1.2, sections 5 and 6.
    // https://www.codercorner.com/MeshContacts.pdf
    private sealed class Bucket(ReaderWriterLock resizeLock)
    {
        public readonly SlimBag<TriangleHit> Hits = new(resizeLock: resizeLock);
        // TriangleMesh welds exact positions. Use the same rule across mesh chunks on one body.
        // Keep the first covering plane. A second face can still support the shape inside a fold.
        private readonly Dictionary<JVector, JVector> coveredVertices = [];
        private readonly Dictionary<(JVector, JVector), JVector> coveredEdges = [];
        private readonly Dictionary<(JVector, JVector), (int Hit, int Edge)> chunkEdges = [];

        public void Resolve(TriangleEdgeCollisionFilter filter)
        {
            var hits = Hits.AsSpan();
            // Faces are already registered. A bucket with no edge hits needs no sort.
            int i = 0;
            while (i < hits.Length && hits[i].Registered) i++;
            if (i == hits.Length) return;

            hits.Sort();
            while (!hits.IsEmpty)
            {
                int count = 1;
                while (count < hits.Length && hits[count].Other == hits[0].Other &&
                       hits[count].Triangle.RigidBody == hits[0].Triangle.RigidBody) count++;

                // Faces sort first. A group ending in a face needs no further work.
                if (!hits[count - 1].Registered) ResolvePair(filter, hits[..count]);
                hits = hits[count..];
            }
        }

        private void ResolvePair(TriangleEdgeCollisionFilter filter, Span<TriangleHit> hits)
        {
            // All triangles in this group share the same body transform, even across chunks.
            var local = filter.GetIncidentShape(hits[0]);
            coveredVertices.Clear();
            coveredEdges.Clear();

            // A seam can have two oblique witnesses and no registered face. In
            // separate meshes neither triangle has a neighbor link to the other.
            int firstEdge = 0;
            while (hits[firstEdge].Registered) firstEdge++;
            bool scanFaces = firstEdge > 0 && hits.Length <= 16;
            for (int i = firstEdge + 1; i < hits.Length; i++)
            {
                if (hits[i].Triangle.Mesh == hits[firstEdge].Triangle.Mesh) continue;
                ResolveChunkEdges(local, hits[firstEdge..]);
                scanFaces = false;
                break;
            }

            // Small terrain patches usually have support for every seam. Search
            // earlier triangles directly until a feature needs the full filter.
            Span<JVector> face = stackalloc JVector[3];
            if (scanFaces)
            {
                for (; firstEdge < hits.Length; firstEdge++)
                {
                    ref var hit = ref hits[firstEdge];
                    hit.GetFace(face);
                    if (!ResolveCovered(local, ref hit, face, hits[..firstEdge])) break;
                }
                if (firstEdge == hits.Length) return;
            }

            // Suppressed hits also extend coverage. Index the resolved prefix
            // in the same order without registering any contacts twice.
            int deferred = 0;
            for (int i = 0; i < hits.Length; i++)
            {
                ref var hit = ref hits[i];
                hit.GetFace(face);
                if (i >= firstEdge && !hit.Registered && !ResolveCovered(local, ref hit, face))
                {
                    var decision = filter.FilterContact(ref hit, local, face);
                    // Reuse the processed portion of the span for deferred hits.
                    if (decision == Decision.Defer) hits[deferred++] = hit;
                    if (decision != Decision.Keep) continue;
                    hit.Register();
                }
                if (i + 1 < hits.Length || deferred > 0) Cover(face, hit.FaceNormal);
            }

            // The broad phase may have excluded a neighbor. Keep the first
            // refined hit on each patch that still has no support.
            foreach (ref var hit in hits[..deferred])
            {
                hit.GetFace(face);
                if (HasSupport(hit.Triangle, face)) continue;
                hit.Register();
                Cover(face, hit.FaceNormal);
            }
        }

        private void ResolveChunkEdges(in IncidentShape local, Span<TriangleHit> hits)
        {
            chunkEdges.Clear();
            Span<JVector> face = stackalloc JVector[3];
            Span<JVector> neighbor = stackalloc JVector[3];
            for (int i = 0; i < hits.Length; i++)
            {
                ref var hit = ref hits[i];
                hit.GetFace(face);
                int edge = hit.WitnessEdge(face, out int corner);
                if (corner >= 0 || Neighbor(hit.Triangle.Mesh, hit.Triangle.Index, edge) >= 0) continue;

                var start = face[(edge + 1) % 3];
                var key = EdgeKey(start, face[(edge + 2) % 3]);
                if (chunkEdges.TryAdd(key, (i, edge))) continue;
                var match = chunkEdges[key];
                ref var other = ref hits[match.Hit];
                if (other.Registered || other.Triangle.Mesh == hit.Triangle.Mesh) continue;

                // A convex ridge can support the original edge normal.
                bool flat = (other.FaceNormal - hit.FaceNormal).LengthSquared() <= Epsilon * Epsilon;
                if (!flat && JVector.Dot(other.FaceNormal, face[edge] - start) <= Epsilon) continue;

                other.GetFace(neighbor);
                var a = other.ClipFace(local, neighbor);
                var b = hit.ClipFace(local, face);
                if (!a.Valid && !b.Valid) continue;
                if (flat)
                {
                    // A deeply embedded shape may separate sooner at an outer
                    // edge. Exclude the shared diagonal on both triangles.
                    var best = !a.Valid || (b.Valid && b.Depth > a.Depth) ? b : a;
                    var body = hit.Triangle.RigidBody;
                    bool fromOther = local.CheckEdges(other.Triangle.Mesh, other.Triangle.Index, ref best, match.Edge, body);
                    if (local.CheckEdges(hit.Triangle.Mesh, hit.Triangle.Index, ref best, edge, body))
                        (a, b) = (default, best);
                    else if (fromOther)
                        (a, b) = (best, default);
                }

                other.Register(a);
                hit.Register(b);
                // Cover the shared feature even if the second triangle alone supports the shape.
                if (!a.Valid) coveredEdges.TryAdd(key, hit.FaceNormal);
            }
        }

        // A shared vertex alone can belong to two disconnected patches. Check
        // for a covered edge anywhere in the fan of the deferred triangle.
        private bool HasSupport(TriangleShape shape, ReadOnlySpan<JVector> face)
        {
            for (int i = 0; i < 3; i++)
            {
                if (!coveredVertices.ContainsKey(face[i])) continue;
                var fan = GetFan(shape.Mesh, shape.Index, i);
                int index = fan.Owner;
                for (int j = 0; j < fan.RayCount; j++)
                    if (coveredEdges.ContainsKey(EdgeKey(face[i], fan.NextVertex(ref index)))) return true;
            }
            return false;
        }

        // Two faces can cover opposite ends of an exposed edge without covering
        // the edge itself. Match the pair of endpoints regardless of winding.
        private static (JVector, JVector) EdgeKey(in JVector a, in JVector b)
        {
            int order = a.X.CompareTo(b.X);
            if (order == 0) order = a.Y.CompareTo(b.Y);
            if (order == 0) order = a.Z.CompareTo(b.Z);
            return order < 0 ? (a, b) : (b, a);
        }

        private void Cover(ReadOnlySpan<JVector> face, in JVector normal)
        {
            for (int i = 0; i < 3; i++)
            {
                coveredVertices.TryAdd(face[i], normal);
                coveredEdges.TryAdd(EdgeKey(face[i], face[(i + 1) % 3]), normal);
            }
        }

        private bool TryGetPlane(ReadOnlySpan<TriangleHit> previous, in JVector start, JVector? end, out JVector normal)
        {
            if (previous.IsEmpty)
                return end.HasValue
                    ? coveredEdges.TryGetValue(EdgeKey(start, end.Value), out normal)
                    : coveredVertices.TryGetValue(start, out normal);

            Span<JVector> face = stackalloc JVector[3];
            foreach (ref readonly var hit in previous)
            {
                hit.GetFace(face);
                if (!face.Contains(start) || (end.HasValue && !face.Contains(end.Value))) continue;
                normal = hit.FaceNormal;
                return true;
            }
            normal = default;
            return false;
        }

        private bool ResolveCovered(in IncidentShape local, ref TriangleHit hit, ReadOnlySpan<JVector> face,
            ReadOnlySpan<TriangleHit> previous = default)
        {
            if (coveredEdges.Count == 0 && previous.IsEmpty) return false;
            int edge = hit.WitnessEdge(face, out int corner);
            var origin = face[corner >= 0 ? corner : (edge + 1) % 3];
            JVector? end = corner >= 0 ? null : face[(edge + 2) % 3];
            if (!TryGetPlane(previous, origin, end, out var adjacent)) return false;

            if (corner >= 0)
            {
                if (JVector.Dot(adjacent, face[(corner + 1) % 3] - origin) <= Epsilon &&
                    JVector.Dot(adjacent, face[(corner + 2) % 3] - origin) <= Epsilon) return true;
            }
            else if (JVector.Dot(adjacent, face[edge] - origin) <= Epsilon) return true;

            // An oblique witness on the seam can hide a floor contact beside a wall.
            // Keep only a clipped face contact in front of the covering plane. A
            // separate mesh chunk would otherwise treat the seam as an exposed edge.
            var support = hit.ClipFace(local, face);
            if (support.Valid && JVector.Dot(support.MeshPoint - origin, adjacent) > Epsilon)
                hit.Register(support);
            return true;
        }
    }
}
