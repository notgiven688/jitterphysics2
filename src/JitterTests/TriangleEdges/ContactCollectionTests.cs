using static JitterTests.TriangleEdges.MeshSetup;

namespace JitterTests.TriangleEdges;

public class ContactCollectionTests
{
    private static World CreateWorld(IParallelExecutor? executor = null) => new(executor) { Gravity = JVector.Zero };

    [Test]
    public void TiltedBoxInCorner_TheWallDoesNotReplaceTheFloor(
        [Values] bool auxiliary, [Values] bool splitMeshes, [Values] bool vertexOnly)
    {
        using World world = new(null) { Gravity = JVector.Zero, EnableAuxiliaryContactPoints = auxiliary };
        JVector a = -2 * JVector.UnitZ, b = 2 * JVector.UnitZ;
        JVector x = 2 * JVector.UnitX, y = 2 * JVector.UnitY;
        JTriangle floor = vertexOnly ? new(JVector.Zero, b + x, a + x) : new(a, b, b + x);
        JTriangle wall = vertexOnly ? new(JVector.Zero, a + y, b + y) : new(a, b + y, b);
        if (splitMeshes)
        {
            var ground = FrictionlessGround(world, new TriangleMesh([floor]));
            ground.AddShape(new TriangleShape(new TriangleMesh([wall]), 0), MassInertiaUpdateMode.Preserve);
        }
        else FrictionlessGround(world, new TriangleMesh([floor, wall]));

        var box = DropTiltedBox(world);
        world.Step((Real)0.005);

        // The first witness lies on the seam, but the lowest edge of the box
        // is 9 mm inside the floor. Only the floor can slow the descent.
        Assert.That(box.Contacts.Count, Is.EqualTo(2));
        Assert.That(box.Contacts.Any(c => c.Handle.Data.Normal.X > (Real)0.999), Is.True);
        Assert.That(box.Contacts.Any(c => c.Handle.Data.Normal.Y > (Real)0.999), Is.True);
        Assert.That(box.Velocity.Y, Is.GreaterThan((Real)(-0.8)));
    }

    [Test]
    public void TiltedBoxInCorner_ReversedFloorDoesNotSupplySupport()
    {
        using var world = CreateWorld();
        JVector a = -2 * JVector.UnitZ, b = 2 * JVector.UnitZ;
        FrictionlessGround(world, new TriangleMesh(
            [a, b, b + 2 * JVector.UnitX, b + 2 * JVector.UnitY], [1, 0, 2, 0, 3, 1]));
        var box = DropTiltedBox(world);
        world.Step((Real)0.005);

        Assert.That(box.Contacts.Single().Handle.Data.Normal.X, Is.GreaterThan((Real)0.999));
        Assert.That(box.Velocity.Y, Is.EqualTo(-1).Within((Real)1e-5));
    }

    private static RigidBody DropTiltedBox(World world)
    {
        var box = world.CreateRigidBody();
        box.AddShape(new BoxShape((Real)0.25, (Real)0.2, (Real)0.15));
        box.Orientation = JQuaternion.CreateRotationZ(4 * MathR.PI / 180);
        box.Position = new((Real)0.127, (Real)0.1035, 0);
        box.Velocity = -JVector.UnitY;
        box.Friction = 0;
        box.Damping = (0, 0);
        return box;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TiltedBoxAcrossMeshes_FlatSeamDoesNotPushSideways(bool reversed)
    {
        using var world = CreateWorld();
        JVector a = -2 * JVector.UnitZ, b = -a;
        var left = new TriangleMesh([a, -2 * JVector.UnitX, b], [0, 1, 2]);
        var right = new TriangleMesh([a, b, 2 * JVector.UnitX], [0, 1, 2]);
        var ground = FrictionlessGround(world, reversed ? right : left);
        ground.AddShape(new TriangleShape(reversed ? left : right, 0), MassInertiaUpdateMode.Preserve);

        // Both chunks report an oblique edge hit. The lowest box edge lies
        // 2 mm inside the right triangle and needs a vertical normal.
        var shape = new BoxShape((Real)0.25, (Real)0.2, (Real)0.15);
        var box = world.CreateRigidBody();
        box.AddShape(shape);
        box.Orientation = JQuaternion.CreateRotationZ(MathR.PI / 4);
        shape.SupportMap(JVector.ConjugatedTransform(-JVector.UnitY, box.Orientation), out var low);
        box.Position = new JVector((Real)0.002, (Real)(-0.005), 0) - JVector.Transform(low, box.Orientation);
        box.Velocity = -JVector.UnitY;
        box.Friction = 0;
        world.Step((Real)0.005);

        Assert.That(box.Contacts.Single().Handle.Data.Normal.Y, Is.GreaterThan((Real)0.999));
        Assert.That(box.Velocity.X, Is.Zero.Within((Real)1e-5));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ShallowValleyAcrossMeshes_OnlyTheSupportingFacePushesTheBall(bool reversed)
    {
        using var world = CreateWorld();
        JVector a = 2 * JVector.UnitZ, b = -a;
        var left = new TriangleMesh([new(-2, 0, 0), a, b], [0, 1, 2]);
        var right = new TriangleMesh([a, new(2, (Real)0.001, 0), b], [0, 1, 2]);
        var ground = FrictionlessGround(world, reversed ? right : left);
        ground.AddShape(new TriangleShape(reversed ? left : right, 0), MassInertiaUpdateMode.Preserve);
        // The sphere overlaps the seam, but its projection onto the rising plane
        // is outside the right triangle. An edge impulse would launch it upwards.
        var ball = DropSphere(world, new SphereShape((Real)0.5), new((Real)(-0.05), (Real)0.496, 0));
        ball.Velocity = 10 * JVector.UnitX;
        world.Step((Real)0.001);

        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
        Assert.That(ball.Velocity.Y, Is.Zero.Within((Real)1e-5));
    }

    [Test]
    public void AlmostParallelEdge_StillNeedsSupportOnTheFiniteTriangle()
    {
        using var world = CreateWorld();
        FrictionlessGround(world, Diamond());
        // The edge normal is within a degree of vertical, but only the left face
        // contains the bottom of the sphere. The second hit would kick it upwards.
        var ball = DropSphere(world, new SphereShape((Real)0.47), new((Real)(-0.004), (Real)0.469, 0));
        ball.Velocity = 12 * JVector.UnitX;
        ball.AngularVelocity = -12 / (Real)0.47 * JVector.UnitZ;
        world.Step((Real)0.001);

        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
        Assert.That(ball.Velocity.Y, Is.Zero.Within((Real)1e-5));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SphereUnderSeam_DoesNotRestoreABackFace(bool sphereFirst)
    {
        using var world = CreateWorld();
        var ball = sphereFirst ? new SphereShape((Real)0.5) : null;
        Ground(world, Diamond());
        var body = DropSphere(world, ball ?? new SphereShape((Real)0.5), new((Real)(-0.02), (Real)(-0.495), 0));

        // The estimate on the shared edge can be oblique. After refinement
        // both hits point into the back face, so neither should be restored.
        world.Step((Real)0.001);
        Assert.That(body.Contacts, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ConeAtSplitRim_FallbackKeepsTheRefinedDepth(bool coneFirst)
    {
        using var world = CreateWorld();
        world.ContactSettings.BiasFactor = 0;
        world.EnableAuxiliaryContactPoints = false;
        var cone = coneFirst ? new ConeShape((Real)0.41, (Real)0.67) : null;
        Ground(world, Strip([new(-2, 0, 0), JVector.Zero], [-2, 0, 2]));
        cone ??= new ConeShape((Real)0.41, (Real)0.67);
        var body = world.CreateRigidBody();
        body.AddShape(cone);
        body.Orientation = JQuaternion.CreateRotationY(210 * MathR.PI / 180) *
                           JQuaternion.CreateRotationZ(120 * MathR.PI / 180);
        cone.SupportMap(JVector.ConjugatedTransform(-JVector.UnitY, body.Orientation), out var low);
        body.Position = new JVector(0, (Real)(-0.01), (Real)0.005) - JVector.Transform(low, body.Orientation);

        // Both triangles can defer to their neighbor. A 10 mm lift clears the
        // whole surface, but restoring the original MPR estimate gives 13 mm.
        world.Step((Real)0.001);
        Assert.That(body.Contacts, Is.Not.Empty);
        foreach (var hit in body.Contacts)
            Assert.That(FirstDepth(hit.Handle.Data), Is.InRange((Real)0.009, (Real)0.01001));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BoxOnSharpCrest_DoesNotProjectThroughTheFarFace(bool auxiliary)
    {
        using var world = CreateWorld();
        world.ContactSettings.BiasFactor = 0;
        world.EnableAuxiliaryContactPoints = auxiliary;
        Ground(world, Strip([new(-2, 0, 0), JVector.Zero, new(-1, -MathR.Sqrt(3), 0)], [-2, 0, 2]));
        var box = new BoxShape((Real)0.85, (Real)0.64, (Real)0.77);
        var body = world.CreateRigidBody();
        body.AddShape(box);
        body.Orientation = JQuaternion.CreateRotationY(MathR.PI / 4);
        box.SupportMap(JVector.ConjugatedTransform(-JVector.UnitY, body.Orientation), out var low);
        body.Position = new JVector(0, (Real)(-0.02), (Real)(-0.01)) - JVector.Transform(low, body.Orientation);

        // Both faces lie below y = 0. No contact should require more than
        // the 20 mm lift that puts the entire box above that plane.
        world.Step((Real)0.001);
        Assert.That(body.Contacts, Is.Not.Empty);
        foreach (var hit in body.Contacts)
            Assert.That(FirstDepth(hit.Handle.Data), Is.LessThanOrEqualTo((Real)0.02001));
    }

    private sealed class AfterFirstPair(Action callback) : IBroadPhaseFilter
    {
        private int calls;

        public bool Filter(IDynamicTreeProxy a, IDynamicTreeProxy b)
        {
            if (++calls == 2) callback();
            return true;
        }
    }

    [Test]
    public void InterruptedPass_DiscardsBufferedHitsAndRestoresPairwiseFiltering()
    {
        using var world = CreateWorld();
        var ground = Ground(world, Fold(-0.2, -0.2));
        var sphere = new SphereShape((Real)0.5);
        var body = DropSphere(world, sphere, (Real)0.496 * JVector.UnitY);
        world.BroadPhaseFilter = new AfterFirstPair(() => throw new InvalidOperationException("Interrupted pass."));

        // Both triangles hit the ridge. Interrupt after the first candidate is queued.
        Assert.Throws<InvalidOperationException>(() => world.Step((Real)0.01));
        world.BroadPhaseFilter = null;
        JVector a = default, b = (Real)(-0.004) * JVector.UnitY, normal = JVector.UnitY;
        Real depth = (Real)0.004;
        Assert.That(world.NarrowPhaseFilter!.Filter(ground.Shapes[0], sphere, ref a, ref b, ref normal, ref depth),
            Is.True);

        body.Position = 5 * JVector.UnitY;
        world.Step((Real)0.01);
        Assert.That(body.Contacts, Is.Empty);
    }

    [Test]
    public void SharedFilter_OverlappingPassesKeepTheirOwnHits()
    {
        using var first = CreateWorld();
        using var second = CreateWorld();
        second.NarrowPhaseFilter = first.NarrowPhaseFilter;
        var mesh = Fold(-0.2, -0.2);
        Ground(first, mesh);
        Ground(second, mesh);
        var a = DropSphere(first, new SphereShape((Real)0.5), (Real)0.496 * JVector.UnitY);
        var b = DropSphere(second, new SphereShape((Real)0.5), (Real)0.496 * JVector.UnitY);

        // Start and finish the second pass between Begin and Flush of the first.
        first.BroadPhaseFilter = new AfterFirstPair(() => second.Step((Real)0.01));
        first.Step((Real)0.01);

        Assert.That(a.Contacts.Count, Is.EqualTo(1));
        Assert.That(b.Contacts.Count, Is.EqualTo(1));
    }

    [Test]
    public void ParallelCollection_ChoosesTheSameRidgeContactsAsSerialCollection()
    {
        var mesh = Fold(-0.2, -0.2);
        int[] Run(IParallelExecutor? executor)
        {
            using var world = CreateWorld(executor);
            world.SolveMode = SolveMode.Deterministic;
            var pairs = new (RigidBody ground, RigidBody ball)[96];
            for (int i = 0; i < pairs.Length; i++)
            {
                var ground = FrictionlessGround(world, mesh);
                ground.Position = 5 * i * JVector.UnitX;
                var ball = DropSphere(world, new SphereShape((Real)0.5), ground.Position + (Real)0.496 * JVector.UnitY);
                pairs[i] = (ground, ball);
            }

            world.Step((Real)0.01);
            return pairs.Select(p =>
            {
                var key = p.ball.Contacts.Single().Handle.Data.Key;
                return key.Key1 == p.ground.Shapes[0].ShapeId ? 0 : 1;
            }).ToArray();
        }

        Assert.That(Run(JitterThreadPool.Shared), Is.EqualTo(Run(null)));
    }

    [TestCase(0, 1)]
    [TestCase(0.00005, 2)]
    public void SeparateMeshesOnOneBody_OnlyShareCoincidentEdges(double gap, int expected)
    {
        using var world = CreateWorld();
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        Real x = (Real)gap / 2;
        var left = new TriangleMesh([new(-2, (Real)(-0.2), 0), new(-x, 0, 2), new(-x, 0, -2)], [0, 1, 2]);
        var right = new TriangleMesh([new(x, 0, 2), new(2, (Real)(-0.2), 0), new(x, 0, -2)], [0, 1, 2]);
        ground.AddShape(new TriangleShape(left, 0), MassInertiaUpdateMode.Preserve);
        ground.AddShape(new TriangleShape(right, 0), MassInertiaUpdateMode.Preserve);
        var ball = DropSphere(world, new SphereShape((Real)0.5), (Real)0.496 * JVector.UnitY);

        world.Step((Real)0.001);
        Assert.That(ball.Contacts.Count, Is.EqualTo(expected));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ExposedLip_FloorFacesTouchingOppositeEndsDoNotHideTheEdge(bool multiThread)
    {
        using World world = new(multiThread ? JitterThreadPool.Shared : null) { Gravity = -10 * JVector.UnitY };
        // The floor slopes down to AB. Each side contains one end of the
        // raised lip CD, but only the end wall contains the whole edge.
        JVector a = JVector.Zero, b = 2 * JVector.UnitX;
        JVector c = new(0, (Real)0.2, 2), d = new(0, (Real)0.2, -2);
        var mesh = new TriangleMesh([a, b, c, d], [0, 2, 1, 0, 1, 3, 3, 2, 0]);
        var ground = FrictionlessGround(world, mesh);
        var ball = DropSphere(world, new SphereShape((Real)0.5), new((Real)0.55, (Real)0.502, 0));
        ground.Restitution = ball.Restitution = 0;
        ball.Damping = (0, 0);
        ball.Velocity = -JVector.UnitX;

        // At 1 m/s the ball can climb at most 5 cm of the 20 cm lip.
        for (int i = 0; i < 120; i++) world.Step((Real)0.005);
        Assert.That(ball.Position.X, Is.GreaterThan((Real)0.3));
        Assert.That(ball.Velocity.X, Is.Positive);
    }

    [Test]
    public void ExposedLipBetweenSeamHits_PreservesEarlierFloorCoverage()
    {
        using var world = CreateWorld();
        // The ball overlaps three floor seams. In depth order the raised lip
        // needs a separate contact after the second seam and before the third.
        const Real x = (Real)(-0.25), height = (Real)0.048;
        var mesh = new TriangleMesh(
            [
                new(-2, 0, 0), new(0, 0, 2), new(0, 0, -2),
                new((Real)0.04, 0, 0), new((Real)0.06, 0, 0), new(2, 0, 0),
                new(x, height, 0), new(x, height, 2), new(x, (Real)0.01, 1)
            ],
            [0, 1, 2, 1, 3, 2, 1, 4, 3, 1, 5, 4, 6, 7, 8]);
        var ground = FrictionlessGround(world, mesh);
        var ball = DropSphere(world, new SphereShape((Real)0.5), new((Real)(-0.03), (Real)0.496, 1));
        ball.Velocity = -JVector.UnitX;

        world.Step((Real)0.001);

        var contacts = ball.Contacts.Select(c => c.Handle.Data.Key.Key1);
        Assert.That(contacts, Is.EquivalentTo(new[] { ground.Shapes[0].ShapeId, ground.Shapes[4].ShapeId }));
    }

    [Test]
    public void SharedMesh_TwoBodiesCanSupportTheSameSphereOnTheSameEdge()
    {
        using var world = CreateWorld(JitterThreadPool.Shared);
        var mesh = Diamond();
        foreach (int side in new[] { -1, 1 })
        {
            var platform = world.CreateRigidBody();
            platform.MotionType = MotionType.Kinematic;
            platform.AddShape(new TriangleShape(mesh, 0), MassInertiaUpdateMode.Preserve);
            platform.Position = (Real)0.05 * side * JVector.UnitX;
            if (side > 0) platform.Orientation = JQuaternion.CreateRotationY(MathR.PI);
        }

        // Two instances of the left half, facing each other across a 10 cm gap.
        var ball = DropSphere(world, new SphereShape((Real)0.5), new(0, (Real)0.496, 0));
        world.Step((Real)0.001);
        var normals = ball.Contacts.Select(a => a.Handle.Data.Normal).ToArray();
        Assert.That(normals, Has.Length.EqualTo(2));
        Assert.That(normals[0].X * normals[1].X, Is.LessThan((Real)(-0.005)));
    }

    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public void BackFaceOfDynamicMesh_RespectsFilterDynamicBodies(bool enabled, int expected)
    {
        using var world = CreateWorld();
        ((TriangleEdgeCollisionFilter)world.NarrowPhaseFilter!).FilterDynamicBodies = enabled;
        var platform = world.CreateRigidBody();
        platform.AddShape(new TriangleShape(Diamond(), 0), MassInertiaUpdateMode.Preserve);
        var sphere = world.CreateRigidBody();
        sphere.AddShape(new SphereShape((Real)0.5));
        sphere.MotionType = MotionType.Static;
        sphere.Position = new JVector(-1, (Real)(-0.496), 0);

        world.Step((Real)0.001);
        Assert.That(platform.Contacts.Count, Is.EqualTo(expected));
    }

    [Test]
    public void SweptContact_ReachesTheSolverInTheSameStep()
    {
        using var world = CreateWorld(JitterThreadPool.Shared);
        FrictionlessGround(world, Diamond());
        var ball = DropSphere(world, new SphereShape((Real)0.5), new((Real)0.05, 1, 0));
        ball.Velocity = -200 * JVector.UnitY;
        ball.EnableCcd = true;

        world.Step((Real)0.01);

        Assert.That(ball.Position.Y, Is.GreaterThanOrEqualTo((Real)0.5));
        Assert.That(ball.Position.Y, Is.LessThan((Real)0.6));
        Assert.That(MathR.Abs(ball.Velocity.X), Is.LessThan((Real)0.001));
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void TranslatedRim_CrossingASplitDoesNotLaunchTheBall(bool ballFirst, bool auxiliary)
    {
        using var world = CreateWorld();
        world.Gravity = (Real)(-9.81) * JVector.UnitY;
        world.SubstepCount = 1;
        world.EnableAuxiliaryContactPoints = auxiliary;
        var sphere = ballFirst ? new SphereShape((Real)0.5) : null;
        var floor = FrictionlessGround(world, Strip([JVector.Zero, 2 * JVector.UnitX], [-2, 0, 2]));
        floor.Orientation = JQuaternion.CreateRotationY(MathR.PI / 4);
        floor.Position = new JVector(50, 0, 0);

        // The entire path lies 5 mm inside a straight outer edge.
        JVector start = new((Real)1.995, (Real)0.5, (Real)(-0.528125));
        var ball = DropSphere(world, sphere ?? new SphereShape((Real)0.5),
            floor.Position + JVector.Transform(start, floor.Orientation));
        ball.Velocity = JVector.Transform(10 * JVector.UnitZ, floor.Orientation);
        ball.Damping = (0, 0);
        for (int i = 0; i < 20; i++)
        {
            world.Step((Real)0.01);
            Assert.That(ball.Position.Y, Is.EqualTo((Real)0.5).Within((Real)0.002), $"Step {i}");
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RollingCapsule_InitialOverlapDoesNotKickInEitherShapeOrder(bool capsuleFirst)
    {
        using var world = CreateWorld();
        world.SubstepCount = 1;
        world.SolverIterations = (6, 2);
        const Real radius = (Real)0.47;
        var capsule = capsuleFirst ? new CapsuleShape(radius, (Real)0.4) : null;
        FrictionlessGround(world, Strip([new(-2, 0, 0), JVector.Zero, new(2, (Real)0.02, 0)],
            [-2, 0, 2], flip: true));

        // The capsule overlaps the ramp by 5 mm. Rolling parallel to the crease
        // should produce no upward impulse from the split at z = 0.
        var body = world.CreateRigidBody();
        body.AddShape(capsule ?? new CapsuleShape(radius, (Real)0.4));
        body.Position = new JVector((Real)0.205, (Real)0.4680735, (Real)(-0.045));
        body.Orientation = JQuaternion.CreateRotationZ(-MathR.PI / 2 + MathR.Atan((Real)0.005));
        body.Friction = 0;
        body.Damping = (0, 0);
        body.Velocity = 10 * JVector.UnitZ;
        body.AngularVelocity = 10 / radius * body.Orientation.GetBasisY();

        world.Step((Real)0.01);

        Assert.That(body.Contacts, Is.Not.Empty);
        Assert.That(body.Velocity.Y, Is.Zero.Within((Real)1e-5));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RollingAlongASplitSlope_KeepsTheSupportingFace(bool multiThread)
    {
        using var world = CreateWorld(multiThread ? JitterThreadPool.Shared : null);
        world.Gravity = (Real)(-9.81) * JVector.UnitY;
        world.SubstepCount = 1;
        world.SolverIterations = (6, 2);
        FrictionlessGround(world, Strip([new(-2, 0, 0), JVector.Zero, new(2, (Real)0.02, 0)],
            [-2, 0, 2], flip: true));

        // The ball rolls parallel to the crease. Crossing z = 0 changes only the triangulation.
        Real Height(Real x) => (Real)0.5 * MathR.Sqrt((Real)1.0001) + x * (Real)0.01;
        const Real x = (Real)0.003;
        var ball = DropSphere(world, new SphereShape((Real)0.5), new(x, Height(x), (Real)(-0.521875)));
        ball.Velocity = 10 * JVector.UnitZ;
        ball.AngularVelocity = 20 * JVector.UnitX;
        ball.Damping = (0, 0);
        for (int i = 0; i < 20; i++)
        {
            world.Step((Real)0.01);
            Assert.That(ball.Position.Y, Is.EqualTo(Height(ball.Position.X)).Within((Real)0.002), $"Step {i}");
        }
    }
}
