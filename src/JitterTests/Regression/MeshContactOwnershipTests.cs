namespace JitterTests.Regression;

public class MeshContactOwnershipTests
{
    private static TriangleMesh Diamond(int left = 0, int right = 0, Real halfEdge = 2)
    {
        int[] a = [0, 1, 2], b = [1, 3, 2];
        return new TriangleMesh(
            [new JVector(-2, 0, 0), new JVector(0, 0, halfEdge), new JVector(0, 0, -halfEdge), new JVector(2, 0, 0)],
            [a[left], a[(left + 1) % 3], a[(left + 2) % 3], b[right], b[(right + 1) % 3], b[(right + 2) % 3]]);
    }

    private static RigidBody Ground(World world, TriangleMesh mesh, bool both = true)
    {
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        ground.Friction = 0;
        ground.AddShape(new TriangleShape(mesh, 0), MassInertiaUpdateMode.Preserve);
        if (both) ground.AddShape(new TriangleShape(mesh, 1), MassInertiaUpdateMode.Preserve);
        return ground;
    }

    private static RigidBody Drop(World world, SphereShape sphere, in JVector position)
    {
        var ball = world.CreateRigidBody();
        ball.AddShape(sphere);
        ball.Friction = 0;
        ball.Position = position;
        ball.Velocity = -JVector.UnitY;
        return ball;
    }

    // The projected bottom misses both faces. The closest point is the exposed
    // vertex at z = 2 for every cyclic permutation of the two triangles.
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void ExposedVertex_IsIndependentOfIndexOrder(bool sphereFirst, bool parallel)
    {
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
        {
            using World world = new() { Gravity = JVector.Zero };
            SphereShape? sphere = sphereFirst ? new SphereShape((Real)0.5) : null;
            Ground(world, Diamond(i, j));
            var ball = Drop(world, sphere ?? new SphereShape((Real)0.5),
                new JVector(0, (Real)0.496, (Real)2.05));

            world.Step((Real)0.01, parallel);
            Assert.That(ball.Contacts.Count, Is.EqualTo(1), $"Orders {i}, {j}");
            Assert.That(ball.Velocity.Y, Is.GreaterThan((Real)(-0.03)));
            Assert.That(ball.Velocity.Z, Is.GreaterThan((Real)0.07));
        }
    }

    // Hiding one half of this diamond also turns its diagonal into a real
    // boundary. The application knows which shapes see the cut. For them
    // the remaining triangle has no internal edges to smooth.
    private sealed class CutDiamond(RigidBodyShape? onlyFor = null) : IBroadPhaseFilter, INarrowPhaseFilter
    {
        private readonly TriangleEdgeCollisionFilter edges = new();
        public int Calls;

        private bool CutApplies(IDynamicTreeProxy a, IDynamicTreeProxy b) =>
            onlyFor == null || a == onlyFor || b == onlyFor;

        public bool Filter(IDynamicTreeProxy a, IDynamicTreeProxy b)
        {
            Interlocked.Increment(ref Calls);
            if (!CutApplies(a, b)) return true;
            return a is not TriangleShape { Index: 1 } && b is not TriangleShape { Index: 1 };
        }

        public bool Filter(RigidBodyShape a, RigidBodyShape b, ref JVector pointA, ref JVector pointB,
            ref JVector normal, ref Real penetration) =>
            CutApplies(a, b) || edges.Filter(a, b, ref pointA, ref pointB, ref normal, ref penetration);
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void DetachedOrExplicitlyCutNeighbor_LeavesAnExposedBoundary(bool attached, bool auxiliary)
    {
        using World world = new() { Gravity = JVector.Zero, EnableAuxiliaryContactPoints = auxiliary };
        var filter = new CutDiamond();
        world.BroadPhaseFilter = filter;
        if (attached) world.NarrowPhaseFilter = filter;
        Ground(world, Diamond(), attached);
        var ball = Drop(world, new SphereShape((Real)0.5), new JVector((Real)0.05, (Real)0.496, 0));

        world.Step((Real)0.01, true);
        Assert.That(filter.Calls, Is.EqualTo(attached ? 2 : 1));
        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
        Assert.That(ball.Velocity.Y, Is.GreaterThan((Real)(-0.03)));
        Assert.That(ball.Velocity.X, Is.GreaterThan((Real)0.07));
    }

    [Test]
    public void SharedMesh_FilterCanExposeTheDiagonalForOneShape()
    {
        using World world = new() { Gravity = JVector.Zero };
        var mesh = Diamond();
        var full = Ground(world, mesh);
        var partial = Ground(world, mesh, false);
        var excluded = new SphereShape((Real)0.5);
        var ordinary = new SphereShape((Real)0.5);
        var ball = Drop(world, excluded, new JVector((Real)0.05, (Real)0.496, 0));
        ball.AddShape(ordinary);
        var filter = new CutDiamond(excluded);
        world.BroadPhaseFilter = filter;
        world.NarrowPhaseFilter = filter;

        world.Step((Real)0.01, true);

        // Only the ordinary sphere can use the full mesh's right face.
        // The remaining three pairs all need the exposed edge on the left.
        var keys = ball.Contacts.Select(a => a.Handle.Data.Key).ToArray();
        Assert.That(keys, Is.EquivalentTo(new[]
        {
            new ArbiterKey(full.Shapes[1].ShapeId, ordinary.ShapeId),
            new ArbiterKey(full.Shapes[0].ShapeId, excluded.ShapeId),
            new ArbiterKey(partial.Shapes[0].ShapeId, ordinary.ShapeId),
            new ArbiterKey(partial.Shapes[0].ShapeId, excluded.ShapeId)
        }));
    }

    [TestCase(0, false)]
    [TestCase(0, true)]
    [TestCase(0.9, false)]
    [TestCase(0.9, true)]
    public void SweptSphereAgainstExposedEdge_PreservesTheSweep(double relaxation, bool excluded)
    {
        using World world = new() { Gravity = JVector.Zero };
        world.ContactSettings.CcdRelaxationFactor = (Real)relaxation;
        if (excluded)
        {
            var filter = new CutDiamond();
            world.BroadPhaseFilter = filter;
            world.NarrowPhaseFilter = filter;
        }
        Ground(world, Diamond(), excluded);
        var ball = Drop(world, new SphereShape((Real)0.5), new JVector((Real)0.05, 1, 0));
        ball.Velocity = -200 * JVector.UnitY;
        ball.EnableCcd = true;

        // A zero relaxation factor makes the filter's scaled depth zero.
        // A fresh discrete query at the start of this sweep would miss.
        JVector normal = default;
        world.PreSubStep += _ =>
        {
            foreach (var arbiter in ball.Contacts) normal = arbiter.Handle.Data.Normal;
        };
        world.Step((Real)0.01, false);
        Assert.That(normal.X, Is.GreaterThan((Real)0.05));
        Assert.That(normal.Y, Is.GreaterThan((Real)0.98));
        Assert.That(ball.Position.Y, Is.GreaterThanOrEqualTo((Real)0.5));
    }

    private sealed class RejectMesh : TriangleEdgeCollisionFilter, INarrowPhaseFilter
    {
        public int Calls;
        bool INarrowPhaseFilter.Filter(RigidBodyShape a, RigidBodyShape b, ref JVector pointA, ref JVector pointB,
            ref JVector normal, ref Real penetration)
        {
            Interlocked.Increment(ref Calls);
            return false;
        }
    }

    [Test]
    public void CustomEdgeFilter_ReceivesEachPairOnce()
    {
        var filter = new RejectMesh();
        using World world = new() { NarrowPhaseFilter = filter };
        Ground(world, Diamond());
        var ball = Drop(world, new SphereShape((Real)0.5), new JVector((Real)0.05, (Real)0.496, 0));
        world.Step((Real)0.01, true);
        Assert.That(filter.Calls, Is.EqualTo(2));
        Assert.That(ball.Contacts, Is.Empty);
    }

    [TestCase(0.04)]
    [TestCase(0.4)]
    [TestCase(4)]
    public void FlatSeam_OnlyTheSupportingFaceContributes(double edgeLength)
    {
        using World world = new() { Gravity = JVector.Zero };
        Ground(world, Diamond(halfEdge: (Real)(edgeLength / 2)));
        var ball = Drop(world, new SphereShape((Real)0.5), new JVector((Real)0.02, (Real)0.496, 0));
        world.Step((Real)0.01, false);
        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
        Assert.That(ball.Velocity.X, Is.Zero.Within((Real)1e-5));
        Assert.That(ball.Velocity.Y, Is.Zero.Within((Real)1e-5));
    }

    // Rounding the contact through world space can put a vertex hit just
    // beyond both incident segments. It is still an internal vertex.
    [Test]
    public void OffsetGrid_InternalVertexDoesNotKickTheSphereSideways()
    {
        using World world = new() { Gravity = JVector.Zero };
        JVector center = new((Real)0.1, 0, (Real)0.1);
        var mesh = new TriangleMesh(
            [center, center + JVector.UnitZ, center + JVector.UnitX, center - JVector.UnitZ, center - JVector.UnitX],
            [0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 1]);
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        ground.AddShapes(TriangleShape.CreateAllShapes(mesh), MassInertiaUpdateMode.Preserve);
        ground.Orientation = JQuaternion.CreateRotationZ((Real)0.32);
        ground.Position = new JVector(27, 4, -68);

        JVector up = ground.Orientation.GetBasisY();
        JVector local = center + new JVector((Real)(-0.03), (Real)0.496, (Real)(-0.03));
        var ball = Drop(world, new SphereShape((Real)0.5),
            ground.Position + JVector.Transform(local, ground.Orientation));
        ball.Velocity = -up;
        world.Step((Real)0.01, false);

        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
        Assert.That(JVector.MaxAbs(ball.Contacts.Single().Handle.Data.Normal - up), Is.LessThan((Real)1e-4));
        Assert.That(JVector.MaxAbs(ball.Velocity), Is.LessThan((Real)1e-4));
    }

    [TestCase(-0.2)]
    [TestCase(0.2)]
    public void Fold_BothTrianglesSupportTheRidgeOrTheirOwnFace(double height)
    {
        using World world = new() { Gravity = JVector.Zero };
        Real y = (Real)height;
        var ground = Ground(world, new TriangleMesh(
            [new JVector(-2, y, 0), new JVector(0, 0, 2), new JVector(0, 0, -2), new JVector(2, y, 0)],
            [0, 1, 2, 1, 3, 2]));
        var ball = Drop(world, new SphereShape((Real)0.5), new JVector(0, (Real)0.496, 0));
        world.Step((Real)0.01, false);

        // The two independent ridge hits should agree on the same axis.
        Assert.That(ball.Contacts.Count, Is.EqualTo(2));
        if (height < 0) Assert.That(MathR.Abs(ball.Velocity.X), Is.LessThan((Real)0.005));
        foreach (var arbiter in ball.Contacts)
        {
            ref var contact = ref arbiter.Handle.Data;
            JVector normal = contact.Normal;
            if (height < 0)
                Assert.That(JVector.MaxAbs(normal - JVector.UnitY), Is.LessThan((Real)0.005));
            else
            {
                var slope = contact.Key.Key1 == ground.Shapes[0].ShapeId ? (Real)0.1 : (Real)(-0.1);
                Assert.That(normal.X / normal.Y, Is.EqualTo(slope).Within((Real)1e-5));
            }
        }
    }

    [Test]
    public void SphereBesideRidge_CanBeSupportedByEitherTriangle()
    {
        using World world = new() { Gravity = JVector.Zero };
        Ground(world, new TriangleMesh(
            [new JVector(-2, (Real)(-0.2), 0), new JVector(0, 0, 2),
                new JVector(0, 0, -2), new JVector(2, (Real)(-0.2), 0)],
            [0, 1, 2, 1, 3, 2]));
        var outward = JVector.Normalize(new JVector((Real)0.1, 1, 0));
        var center = (Real)0.496 * outward + (Real)0.005 * JVector.UnitX;
        var ball = Drop(world, new SphereShape((Real)0.5), center);
        world.Step((Real)0.01, false);

        // The two estimates can fall on opposite sides of the ridge's
        // angular limit. Assigning it to triangle 0 can lose all support.
        Assert.That(ball.Contacts, Is.Not.Empty);
        foreach (var hit in ball.Contacts)
            Assert.That(JVector.Dot(hit.Handle.Data.Normal, outward), Is.GreaterThan((Real)0.999));
    }

    [Test]
    public void OpenNotch_RetainsBothBoundaryEdgesNearTheTip()
    {
        using World world = new()
        {
            Gravity = JVector.Zero,
            NarrowPhaseFilter = new TriangleEdgeCollisionFilter { EdgeThreshold = (Real)0.05 }
        };
        Ground(world, new TriangleMesh(
            [new JVector(-2, 0, 3), new JVector(0, 0, 1), new JVector(0, 0, -1), new JVector(2, 0, 3)],
            [0, 1, 2, 1, 3, 2]));
        var ball = Drop(world, new SphereShape((Real)0.5), new JVector(0, (Real)0.496, (Real)1.04));
        world.Step((Real)0.01, false);

        Assert.That(ball.Contacts.Count, Is.EqualTo(2));
        var normals = ball.Contacts.Select(a => a.Handle.Data.Normal).ToArray();
        Assert.That(normals[0].X * normals[1].X, Is.LessThan(0));
        Assert.That(normals.Min(n => n.Z), Is.GreaterThan((Real)0.02));
    }

    [Test]
    public void ShallowBoxAtOpenBoundary_UsesTheShortestSeparation()
    {
        using World world = new() { Gravity = JVector.Zero };
        Ground(world, Diamond());
        var box = world.CreateRigidBody();
        box.AddShape(new BoxShape((Real)0.6, (Real)0.4, (Real)0.5));
        box.Orientation = JQuaternion.CreateRotationZ(91 * MathR.PI / 180);
        box.Position = new JVector((Real)0.225, (Real)0.297, (Real)2.2);
        world.Step((Real)0.001, false);

        // The lowest edge overlaps the right triangle. The shallow MPR
        // estimate alone can instead select a nearly horizontal axis.
        Assert.That(box.Contacts.Count, Is.EqualTo(1));
        var contact = box.Contacts.Single().Handle.Data;
        Assert.That(contact.Normal.Y, Is.GreaterThan((Real)0.999));
        Assert.That(contact.Contact0.Depth, Is.EqualTo((Real)0.006445).Within((Real)1e-5));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TiltedWheelGrazingExposedTip_DoesNotProjectTheEndCap(bool wheelFirst)
    {
        using World world = new() { Gravity = JVector.Zero };
        var shape = wheelFirst ? new CylinderShape((Real)0.4, (Real)0.5) : null;
        Ground(world, new TriangleMesh(
            [new JVector(0, 0, -1), new JVector(0, 0, 1), new JVector(-1, -1, 0), new JVector(1, 0, 0)],
            [0, 2, 1, 1, 3, 0]), false);
        var wheel = world.CreateRigidBody();
        wheel.AddShape(shape ?? new CylinderShape((Real)0.4, (Real)0.5));
        wheel.Orientation = JQuaternion.CreateRotationZ(MathR.PI / 4);
        wheel.Position = new JVector((Real)0.4, (Real)0.3, 1);
        world.Step((Real)0.001, false);

        // The radial overlap is 5 mm. Projecting the cap onto the inclined
        // plane instead would give a depth of 271 mm in a perpendicular direction.
        Assert.That(wheel.Contacts.Count, Is.EqualTo(1));
        foreach (var arbiter in wheel.Contacts)
        {
            ref var data = ref arbiter.Handle.Data;
            JVector radial = JVector.Normalize(JVector.UnitX + JVector.UnitY);
            Assert.That(JVector.Dot(data.Normal, wheelFirst ? -radial : radial), Is.GreaterThan((Real)0.999));
            Assert.That(data.Contact0.Depth, Is.EqualTo((Real)0.005025).Within((Real)0.00005));
        }
    }

    // Reduced from a wheel rolling on a 40 mm grid. At this orientation the
    // side of the wheel just touches the first triangle. Its discrete MPR
    // depth can round to -8e-9. Preserving that point as a sweep anchor puts
    // the load 79 mm ahead of the axle and launches the wheel at 1.38 m/s.
    [Test]
    public void TangentWheelOnGrid_DiscreteContactDoesNotBecomeASweep()
    {
        using World world = new() { SubstepCount = 10, SolverIterations = (6, 2) };
        TriangleMesh mesh = new(
            [new JVector(0.2f, 0, 1.4f), new JVector(0.2f, 0, 1.44f), new JVector(0.24f, 0, 1.4f),
                new JVector(-1, 0, 1.4f), new JVector(-1, 0, 2), new JVector(0.2f, 0, 2),
                new JVector(0.24f, 0, 1.44f)],
            [0, 1, 2, 0, 3, 1, 1, 3, 4, 1, 4, 5, 2, 1, 6]);
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        ground.AddShapes(TriangleShape.CreateAllShapes(mesh), MassInertiaUpdateMode.Preserve);

        var wheel = world.CreateRigidBody();
        wheel.AddShape(new CylinderShape((Real)0.4, (Real)0.47));
        wheel.SetMassInertia((Real)0.95);
        wheel.Friction = (Real)1.2;
        wheel.Orientation = new JQuaternion(-0.20835686f, -0.20835699f, -0.67571247f, 0.6757126f);
        wheel.Position = new JVector(-1.14145536e-7f, 0.46200034f, 1.5188459f);
        JVector axle = wheel.Orientation.GetBasisY();
        wheel.Velocity = (Real)9.4 * (JVector.UnitY % axle);
        wheel.AngularVelocity = -20 * axle;
        world.Step((Real)0.01, false);

        Assert.That(wheel.Contacts, Is.Not.Empty);
        Assert.That(MathR.Abs(wheel.Velocity.Y), Is.LessThan((Real)0.01));
    }

    // The sphere overlaps all three triangles. The closest edge of triangle 2
    // leads to 1, but only 0 covers the bottom of the sphere. Stopping at 1
    // would apply a spurious lateral impulse at the second seam.
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void TwoSeamsUnderOneShape_ResolveToTheSupportingFace(bool reversed, bool parallel)
    {
        using World world = new() { Gravity = JVector.Zero };
        TriangleMesh mesh = new(
            [new JVector(-2, 0, 0), new JVector(0, 0, 2), new JVector(0, 0, -2),
                new JVector((Real)0.04, 0, 0), new JVector(2, 0, 0)],
            [0, 1, 2, 1, 3, 2, 1, 4, 3]);
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        for (int i = 0; i < 3; i++)
            ground.AddShape(new TriangleShape(mesh, reversed ? 2 - i : i), MassInertiaUpdateMode.Preserve);

        var ball = Drop(world, new SphereShape((Real)0.5), new JVector((Real)(-0.03), (Real)0.496, 1));
        world.Step((Real)0.01, parallel);
        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
        Assert.That(JVector.MaxAbs(ball.Velocity), Is.LessThan((Real)1e-5));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CoplanarSeam_BoxKeepsFullDepthAndSurfaceAnchors(bool boxFirst)
    {
        using World world = new() { Gravity = JVector.Zero, EnableAuxiliaryContactPoints = false };
        var shape = boxFirst ? new BoxShape(1) : null;
        Ground(world, Diamond());
        var box = world.CreateRigidBody();
        box.AddShape(shape ?? new BoxShape(1));
        box.Position = new JVector((Real)0.35, (Real)0.48, 0);

        world.Step((Real)0.001, false);
        Assert.That(box.Contacts, Is.Not.Empty);
        foreach (var arbiter in box.Contacts)
        {
            ref var data = ref arbiter.Handle.Data;
            var contact = data.Contact0;
            JVector onGround = boxFirst ? contact.Position2 : contact.Position1;
            JVector onBox = boxFirst ? contact.Position1 : contact.Position2;
            Assert.That(onGround.Y, Is.Zero.Within((Real)1e-5));
            Assert.That(onBox.Y, Is.EqualTo((Real)(-0.5)).Within((Real)1e-5));
        }
    }

    // At 93 degrees neither triangle in isolation supplies the shortest
    // separating axis of the diamond. The box extends down to z = 1.99.
    // Moving it 10 mm along +Z clears both triangles at their common tip.
    [TestCase(false, false, false)]
    [TestCase(false, true, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, false)]
    [TestCase(false, true, true)]
    [TestCase(true, false, true)]
    public void BoxAtSplitTip_SeparatesAlongTheOutsideOfThePatch(bool boxFirst, bool auxiliary, bool transformed)
    {
        using World world = new() { Gravity = JVector.Zero, EnableAuxiliaryContactPoints = auxiliary };
        var mesh = Diamond();
        var shape = boxFirst ? new BoxShape((Real)0.6, (Real)0.4, (Real)0.5) : null;
        var ground = Ground(world, mesh);
        if (transformed)
        {
            ground.MotionType = MotionType.Kinematic;
            ground.Orientation = JQuaternion.CreateRotationY((Real)0.27);
            ground.Position = new JVector(2, 3, 4);
        }

        var box = world.CreateRigidBody();
        box.AddShape(shape ?? new BoxShape((Real)0.6, (Real)0.4, (Real)0.5));
        box.Orientation = ground.Orientation * JQuaternion.CreateRotationZ(93 * MathR.PI / 180);
        JVector position = new((Real)0.175, (Real)0.297, (Real)2.24);
        box.Position = ground.Position + JVector.Transform(position, ground.Orientation);
        world.Step((Real)0.001, false);

        Assert.That(box.Contacts.Count, Is.EqualTo(1));
        var contact = box.Contacts.Single().Handle.Data;
        JVector normal = boxFirst ? -contact.Normal : contact.Normal;
        Assert.That(JVector.Dot(normal, ground.Orientation.GetBasisZ()), Is.GreaterThan((Real)0.999));
        Assert.That(contact.Contact0.Depth, Is.EqualTo((Real)0.01).Within((Real)1e-5));
        JVector point = boxFirst ? contact.Contact0.Position2 : contact.Contact0.Position1;
        Assert.That(JVector.MaxAbs(point - new JVector(0, 0, 2)), Is.LessThan((Real)1e-5));
    }

    [Test]
    public void RimInsideRightFace_RoundingAtTheTipCannotTurnSupportSideways()
    {
        using World world = new() { Gravity = JVector.Zero };
        var ground = Ground(world, Diamond());
        var wheel = world.CreateRigidBody();
        var cylinder = new CylinderShape((Real)0.4, (Real)0.5);
        wheel.AddShape(cylinder);
        wheel.Orientation = JQuaternion.CreateRotationY(MathR.PI / 180) *
                            JQuaternion.CreateRotationZ(89 * MathR.PI / 180);
        cylinder.SupportMap(JVector.ConjugatedTransform(-JVector.UnitY, wheel.Orientation), out var rim);
        JVector support = new((Real)0.002, (Real)(-0.005), (Real)1.94);
        wheel.Position = support - JVector.Transform(rim, wheel.Orientation);
        world.Step((Real)0.001, false);

        // The raw triangle witness can be one ULP shy of the vertex at z = 2.
        Assert.That(wheel.Contacts.Count, Is.EqualTo(1));
        var contact = wheel.Contacts.Single().Handle.Data;
        Assert.That(contact.Key.Key1, Is.EqualTo(ground.Shapes[1].ShapeId));
        Assert.That(contact.Normal.Y, Is.GreaterThan((Real)0.999));
        Assert.That(JVector.MaxAbs(contact.Contact0.Position2 - rim), Is.LessThan((Real)1e-5));
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void WheelAtSplitTip_MatchesTheUnsplitSurface(bool reverse, bool subdivide)
    {
        using World world = new() { Gravity = JVector.Zero };
        var mesh = subdivide
            ? new TriangleMesh(
                [new JVector(-2, 0, 0), new JVector(0, 0, 2), new JVector(0, 0, -2), new JVector(2, 0, 0),
                    new JVector(-1, 0, -1), new JVector(1, 0, -1)],
                [0, 1, 4, 4, 1, 2, 2, 1, 5, 5, 1, 3])
            : Diamond();
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        int last = mesh.Indices.Length - 1;
        for (int i = 0; i <= last; i++)
            ground.AddShape(new TriangleShape(mesh, reverse ? last - i : i), MassInertiaUpdateMode.Preserve);

        var wheel = world.CreateRigidBody();
        var cylinder = new CylinderShape((Real)0.4, (Real)0.5);
        wheel.AddShape(cylinder);
        wheel.Orientation = JQuaternion.CreateRotationZ(92 * MathR.PI / 180);
        cylinder.SupportMap(JVector.ConjugatedTransform(-JVector.UnitY, wheel.Orientation), out var rim);
        wheel.Position = new JVector((Real)(-0.015), (Real)(-0.016), 2) - JVector.Transform(rim, wheel.Orientation);
        wheel.Velocity = -JVector.UnitY;
        wheel.Friction = 0;

        // A diagonal ending at the tip can produce a nearly horizontal normal.
        // The actual support lies on the outer edge of triangle 0.
        var patch = new VertexSupportMap(mesh.Vertices);
        Assert.That(NarrowPhase.MprEpa(patch, cylinder, wheel.Orientation, wheel.Position,
            out var onPatch, out _, out var normal, out _, epaThreshold: 0), Is.True);
        world.Step((Real)0.001, false);

        Assert.That(wheel.Contacts.Count, Is.EqualTo(1));
        var contact = wheel.Contacts.Single().Handle.Data;
        Assert.That(JVector.MaxAbs(contact.Normal - normal), Is.LessThan((Real)0.001));
        Assert.That(JVector.MaxAbs(contact.Contact0.Position1 - onPatch), Is.LessThan((Real)0.001));
        Assert.That(contact.Key.Key1, Is.EqualTo(ground.Shapes[reverse ? last : 0].ShapeId));
        Assert.That(wheel.Velocity.Y, Is.GreaterThan((Real)(-0.25)));
    }
}
