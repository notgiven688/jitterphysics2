using static JitterTests.TriangleEdges.MeshSetup;

namespace JitterTests.TriangleEdges;

public class BoundaryTests
{
    private static TriangleMesh Ramp(int slope) => new(
        [new(0, 0, -1), new(0, 0, 1), new(-1, slope, 0)], [0, 2, 1]);

    // The wheel rests against the exposed edge, with the axle tilted 45 degrees.
    [TestCase(0, false)]
    [TestCase(0, true)]
    [TestCase(-1, false)]
    [TestCase(-1, true)]
    public void CylinderBeyondExposedEdge_KeepsRadialContact(int slope, bool cylinderFirst)
    {
        using World world = new();
        var triangle = Ground(world, Ramp(slope)).Shapes[0];

        var cylinder = new CylinderShape((Real)0.4, (Real)0.5);
        var wheel = world.CreateRigidBody();
        wheel.AddShape(cylinder);
        wheel.Orientation = JQuaternion.CreateRotationZ(MathR.PI / 4);
        wheel.Position = new JVector((Real)0.4, (Real)0.3, 0);

        RigidBodyShape a = cylinderFirst ? cylinder : triangle;
        RigidBodyShape b = cylinderFirst ? triangle : cylinder;
        Assert.That(NarrowPhase.MprEpa(a, b, a.RigidBody.Orientation, b.RigidBody.Orientation,
            a.RigidBody.Position, b.RigidBody.Position, out var pA, out var pB, out var normal, out var depth), Is.True);
        Assert.That(world.NarrowPhaseFilter!.Filter(a, b, ref pA, ref pB, ref normal, ref depth), Is.True);
        JVector radial = JVector.Normalize(JVector.UnitX + JVector.UnitY);
        Real overlap = (Real)0.5 - JVector.Dot(wheel.Position, radial);
        const Real epsilon = (Real)1e-5;
        Assert.That(JVector.MaxAbs(normal - (cylinderFirst ? -radial : radial)), Is.LessThan(epsilon));
        Assert.That(depth, Is.EqualTo(overlap).Within(epsilon));

        CollisionManifold manifold = default;
        manifold.BuildManifold(a, b, pA, pB, normal);

        Assert.That(manifold.Count, Is.EqualTo(1));
        JVector onEdge = cylinderFirst ? manifold.ManifoldB[0] : manifold.ManifoldA[0];
        JVector onWheel = cylinderFirst ? manifold.ManifoldA[0] : manifold.ManifoldB[0];
        Assert.That(JVector.MaxAbs(onEdge), Is.LessThan(epsilon));
        Assert.That(JVector.MaxAbs(onWheel + overlap * radial), Is.LessThan(epsilon));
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
            using World world = new(parallel ? JitterThreadPool.Shared : null) { Gravity = JVector.Zero };
            SphereShape? sphere = sphereFirst ? new SphereShape((Real)0.5) : null;
            FrictionlessGround(world, Diamond(i, j));
            var ball = DropSphere(world, sphere ?? new SphereShape((Real)0.5),
                new JVector(0, (Real)0.496, (Real)2.05));

            world.Step((Real)0.01);
            Assert.That(ball.Contacts.Count, Is.EqualTo(1), $"Orders {i}, {j}");
            Assert.That(ball.Velocity.Y, Is.GreaterThan((Real)(-0.03)));
            Assert.That(ball.Velocity.Z, Is.GreaterThan((Real)0.07));
        }
    }

    [Test]
    public void OpenNotch_RetainsBothBoundaryEdgesNearTheTip()
    {
        using World world = new(null)
        {
            Gravity = JVector.Zero,
            NarrowPhaseFilter = new TriangleEdgeCollisionFilter { EdgeThreshold = (Real)0.05 }
        };
        FrictionlessGround(world, new TriangleMesh(
            [new JVector(-2, 0, 3), new JVector(0, 0, 1), new JVector(0, 0, -1), new JVector(2, 0, 3)],
            [0, 1, 2, 1, 3, 2]));
        var ball = DropSphere(world, new SphereShape((Real)0.5), new JVector(0, (Real)0.496, (Real)1.04));
        world.Step((Real)0.01);

        Assert.That(ball.Contacts.Count, Is.EqualTo(2));
        var normals = ball.Contacts.Select(a => a.Handle.Data.Normal).ToArray();
        Assert.That(normals[0].X * normals[1].X, Is.LessThan(0));
        Assert.That(normals.Min(n => n.Z), Is.GreaterThan((Real)0.02));
    }

    // The diagonal from (-1, 0, 0) to (0, 0, 1) has only one endpoint on the
    // boundary. Crossing its midpoint must not change which way the capsule exits.
    [Test]
    public void CapsuleAcrossDiagonalMidpoint_UsesTheShortestSeparation(
        [Values(0.10, 0.49, 1.08)] double height, [Values] bool splitMeshes)
    {
        var mesh = Strip([new(-1, 0, 0), JVector.Zero, JVector.UnitX], [-1, 0, 1, 2], flip: true);
        const Real radius = (Real)0.1;
        for (int i = -1; i <= 1; i++)
        {
            using World world = new(splitMeshes ? JitterThreadPool.Shared : null) { Gravity = JVector.Zero };
            world.ContactSettings.BiasFactor = 0;
            if (splitMeshes)
            {
                // Even a chunk beyond the capsule can continue an edge that
                // would otherwise look like a shorter exit along Z.
                var ground = world.CreateRigidBody();
                ground.MotionType = MotionType.Static;
                var v = mesh.Vertices;
                foreach (ref readonly var t in mesh.Indices)
                {
                    var chunk = new TriangleMesh([v[t.IndexA], v[t.IndexB], v[t.IndexC]], [0, 1, 2]);
                    ground.AddShape(new TriangleShape(chunk, 0), MassInertiaUpdateMode.Preserve);
                }
            }
            else Ground(world, mesh);
            var capsule = world.CreateRigidBody();
            capsule.AddShape(new CapsuleShape(radius, 2));
            Real offset = i * (Real)0.001;
            capsule.Position = new JVector((Real)(-0.5) + offset, (Real)height, (Real)0.5 + offset);

            Real sideways = capsule.Position.X + radius + 1;
            Real upwards = 1 + radius - capsule.Position.Y;
            JVector expected = sideways < upwards ? -JVector.UnitX : JVector.UnitY;
            world.Step((Real)1 / 60);

            Assert.That(capsule.Contacts.Count, Is.Positive, $"Offset {offset}");
            foreach (var arbiter in capsule.Contacts)
            {
                ref var contact = ref arbiter.Handle.Data;
                Assert.That(JVector.Dot(contact.Normal, expected), Is.GreaterThan((Real)0.999), $"Offset {offset}");
                Assert.That(FirstDepth(contact), Is.EqualTo(MathR.Min(sideways, upwards)).Within((Real)1e-4),
                    $"Offset {offset}");
            }
        }
    }

    [Test]
    public void ShallowBoxAtOpenBoundary_UsesTheShortestSeparation()
    {
        using World world = new(null) { Gravity = JVector.Zero };
        FrictionlessGround(world, Diamond());
        var box = world.CreateRigidBody();
        box.AddShape(new BoxShape((Real)0.6, (Real)0.4, (Real)0.5));
        box.Orientation = JQuaternion.CreateRotationZ(91 * MathR.PI / 180);
        box.Position = new JVector((Real)0.225, (Real)0.297, (Real)2.2);
        world.Step((Real)0.001);

        // The lowest edge overlaps the right triangle. The shallow MPR
        // estimate alone can instead select a nearly horizontal axis.
        Assert.That(box.Contacts.Count, Is.EqualTo(1));
        var contact = box.Contacts.Single().Handle.Data;
        Assert.That(contact.Normal.Y, Is.GreaterThan((Real)0.999));
        Assert.That(FirstDepth(contact), Is.EqualTo((Real)0.006445).Within((Real)1e-5));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TiltedWheelGrazingExposedTip_DoesNotProjectTheEndCap(bool wheelFirst)
    {
        using World world = new(null) { Gravity = JVector.Zero };
        var shape = wheelFirst ? new CylinderShape((Real)0.4, (Real)0.5) : null;
        FrictionlessGround(world, Ramp(-1));
        var wheel = world.CreateRigidBody();
        wheel.AddShape(shape ?? new CylinderShape((Real)0.4, (Real)0.5));
        wheel.Orientation = JQuaternion.CreateRotationZ(MathR.PI / 4);
        wheel.Position = new JVector((Real)0.4, (Real)0.3, 1);
        world.Step((Real)0.001);

        // The radial overlap is 5 mm. Projecting the cap onto the inclined
        // plane instead would give a depth of 271 mm in a perpendicular direction.
        Assert.That(wheel.Contacts.Count, Is.EqualTo(1));
        foreach (var arbiter in wheel.Contacts)
        {
            ref var data = ref arbiter.Handle.Data;
            JVector radial = JVector.Normalize(JVector.UnitX + JVector.UnitY);
            Assert.That(JVector.Dot(data.Normal, wheelFirst ? -radial : radial), Is.GreaterThan((Real)0.999));
            Assert.That(FirstDepth(data), Is.EqualTo((Real)0.005025).Within((Real)0.00005));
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
        using World world = new(null) { Gravity = JVector.Zero, EnableAuxiliaryContactPoints = auxiliary };
        var mesh = Diamond();
        var shape = boxFirst ? new BoxShape((Real)0.6, (Real)0.4, (Real)0.5) : null;
        var ground = FrictionlessGround(world, mesh);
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
        world.Step((Real)0.001);

        Assert.That(box.Contacts.Count, Is.EqualTo(1));
        var contact = box.Contacts.Single().Handle.Data;
        JVector normal = boxFirst ? -contact.Normal : contact.Normal;
        Assert.That(JVector.Dot(normal, ground.Orientation.GetBasisZ()), Is.GreaterThan((Real)0.999));
        Assert.That(FirstDepth(contact), Is.EqualTo((Real)0.01).Within((Real)1e-5));
        JVector point = boxFirst ? contact.Contact0.Position2 : contact.Contact0.Position1;
        Assert.That(JVector.MaxAbs(point - new JVector(0, 0, 2)), Is.LessThan((Real)1e-5));
    }

    [Test]
    public void RimInsideRightFace_RoundingAtTheTipCannotTurnSupportSideways()
    {
        using World world = new(null) { Gravity = JVector.Zero };
        var ground = FrictionlessGround(world, Diamond());
        var wheel = world.CreateRigidBody();
        var cylinder = new CylinderShape((Real)0.4, (Real)0.5);
        wheel.AddShape(cylinder);
        wheel.Orientation = JQuaternion.CreateRotationY(MathR.PI / 180) *
                            JQuaternion.CreateRotationZ(89 * MathR.PI / 180);
        cylinder.SupportMap(JVector.ConjugatedTransform(-JVector.UnitY, wheel.Orientation), out var rim);
        JVector support = new((Real)0.002, (Real)(-0.005), (Real)1.94);
        wheel.Position = support - JVector.Transform(rim, wheel.Orientation);
        world.Step((Real)0.001);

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
        using World world = new(null) { Gravity = JVector.Zero };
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
        world.Step((Real)0.001);

        Assert.That(wheel.Contacts.Count, Is.EqualTo(1));
        var contact = wheel.Contacts.Single().Handle.Data;
        Assert.That(JVector.MaxAbs(contact.Normal - normal), Is.LessThan((Real)0.001));
        Assert.That(JVector.MaxAbs(contact.Contact0.Position1 - onPatch), Is.LessThan((Real)0.001));
        Assert.That(contact.Key.Key1, Is.EqualTo(ground.Shapes[reverse ? last : 0].ShapeId));
        Assert.That(wheel.Velocity.Y, Is.GreaterThan((Real)(-0.25)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void WheelOverSplitBoundary_KeepsTheContactOnTheOuterEdge(bool wheelFirst)
    {
        using World world = new(null) { Gravity = JVector.Zero };
        var cylinder = wheelFirst ? new CylinderShape((Real)0.4, (Real)0.5) : null;
        var mesh = Strip([new(-2, 0, 0), JVector.Zero, new(2, 0, 0)], [-2, 0, 2]);
        Ground(world, mesh);
        cylinder ??= new CylinderShape((Real)0.4, (Real)0.5);
        var wheel = world.CreateRigidBody();
        wheel.AddShape(cylinder);
        wheel.Orientation = JQuaternion.CreateRotationZ(70 * MathR.PI / 180);
        cylinder.SupportMap(JVector.ConjugatedTransform(-JVector.UnitY, wheel.Orientation), out var rim);
        // The lowest point of the wheel is just beyond the straight edge at z = 2.
        wheel.Position = new JVector(0, (Real)(-0.01), (Real)2.005) - JVector.Transform(rim, wheel.Orientation);
        wheel.Velocity = -JVector.UnitY;
        world.Step((Real)0.001);

        Assert.That(wheel.Contacts.Count, Is.Positive);
        foreach (var arbiter in wheel.Contacts)
        {
            ref var contact = ref arbiter.Handle.Data;
            JVector normal = wheelFirst ? -contact.Normal : contact.Normal;
            Assert.That(normal.Y, Is.GreaterThan((Real)0.999));
            Assert.That(normal.Z, Is.GreaterThan(0));
            Assert.That(MathR.Abs(normal.X), Is.LessThan((Real)1e-5));
            Assert.That(FirstDepth(contact), Is.EqualTo((Real)0.01).Within((Real)0.0001));
        }
    }
}
