namespace JitterTests.Behavior;

public class ContactLifecycleTests
{
#if USE_DOUBLE_PRECISION
    private const Real Tolerance = 1e-12;
#else
    private const Real Tolerance = 1e-5f;
#endif

    [TestCase(false)]
    [TestCase(true)]
    public void ContactIteration_ConservesLinearAndAngularMomentum(bool applyBias)
    {
        using var world = new World();
        var body1 = world.CreateRigidBody();
        var body2 = world.CreateRigidBody();
        body1.SetMassInertia(JSymmetricMatrix.CreateScale(3, 5, 7), 2);
        body2.SetMassInertia(JSymmetricMatrix.CreateScale(4, 6, 9), 3);
        body1.Position = new JVector(-0.6f, 0.3f, 0.4f);
        body2.Position = new JVector(0.8f, -0.2f, -0.5f);
        body1.Orientation = JQuaternion.CreateRotationX((Real)0.4) * JQuaternion.CreateRotationZ((Real)0.7);
        body2.Orientation = JQuaternion.CreateRotationY((Real)0.6) * JQuaternion.CreateRotationX((Real)0.3);
        body1.Velocity = new JVector(2, 3, -1);
        body2.Velocity = new JVector(-1, -2, 0.5f);
        body1.AngularVelocity = new JVector(0.2f, -0.4f, 0.1f);
        body2.AngularVelocity = new JVector(-0.3f, 0.1f, 0.5f);

        ContactData contact = default;
        contact.Init(body1, body2);
        contact.ResetMode();
        contact.Friction = (Real)0.75;
        contact.Restitution = 0;
        JVector point = new(0.1f, 0.4f, 0.5f);
        contact.AddContact(point, point, JVector.Normalize(new JVector(0.3f, 1, -0.4f)));

        contact.PrepareForIteration(new TimeStep((Real)0.01));
        contact.Contact0.PenaltyBias = 1;

        JSymmetricMatrix.Inverse(body1.Data.InverseInertiaWorld, out var inertia1);
        JSymmetricMatrix.Inverse(body2.Data.InverseInertiaWorld, out var inertia2);

        JVector LinearMomentum() => 2 * body1.Velocity + 3 * body2.Velocity;
        JVector AngularMomentum() => body1.Position % (2 * body1.Velocity)
            + body2.Position % (3 * body2.Velocity)
            + JVector.Transform(body1.AngularVelocity, inertia1)
            + JVector.Transform(body2.AngularVelocity, inertia2);

        JVector linearMomentum = LinearMomentum();
        JVector angularMomentum = AngularMomentum();
        JVector initialAngularVelocity = body1.AngularVelocity;

        for (int i = 0; i < 8; i++)
        {
            contact.Iterate(applyBias);

            Assert.That(JVector.MaxAbs(LinearMomentum() - linearMomentum), Is.LessThan(10 * Tolerance));
            Assert.That(JVector.MaxAbs(AngularMomentum() - angularMomentum), Is.LessThan(10 * Tolerance));
        }

        Assert.That(contact.Contact0.Impulse, Is.GreaterThan(Tolerance));
        Assert.That(MathR.Abs(contact.Contact0.TangentImpulse1) + MathR.Abs(contact.Contact0.TangentImpulse2),
            Is.GreaterThan(Tolerance));
        Assert.That(JVector.MaxAbs(body1.AngularVelocity - initialAngularVelocity), Is.GreaterThan(Tolerance));
    }

    [TestCase(0.005, 2.0)]
    [TestCase(0.1, -0.9)]
    public void ExplicitLinearOnlyContact_IgnoresAngularSurfaceVelocity(double gap, double target)
    {
        using var world = new World();
        var wall = world.CreateRigidBody();
        var wallShape = new SphereShape(1);
        wall.AddShape(wallShape);
        wall.MotionType = MotionType.Static;
        var body = world.CreateRigidBody();
        var shape = new SphereShape(1);
        body.AddShape(shape);
        body.SetMassInertia(1);
        body.Velocity = new JVector(-2, 0, 0);
        body.AngularVelocity = new JVector(0, 0, 10);

        body.Restitution = 1;
        world.RegisterContact(wallShape.ShapeId, shape.ShapeId, wall, body,
            new JVector(-(Real)gap, 1, 0), new JVector(0, 1, 0), JVector.UnitX,
            ContactData.SolveMode.Angular);
        Assert.That(world.GetArbiter(wallShape.ShapeId, shape.ShapeId, out var arbiter), Is.True);
        ref ContactData contact = ref arbiter!.Handle.Data;
        contact.Friction = 0;

        Assert.That(contact.Contact0.Bias, Is.EqualTo(2).Within(Tolerance));

        contact.PrepareForIteration(new TimeStep((Real)0.1));

        contact.Iterate(true);

        Assert.That(body.Velocity.X, Is.EqualTo((Real)target).Within(Tolerance));
        Assert.That(body.AngularVelocity, Is.EqualTo(new JVector(0, 0, 10)));
    }

    [TestCase(0)]
    [TestCase(8)]
    public void GeneratedCcdContactRespondsToRotation(double initialSpin)
    {
        using var world = new World(null)
        {
            Gravity = JVector.Zero,
            SubstepCount = 1,
            SolverIterations = (4, 2)
        };
        var wall = world.CreateRigidBody();
        var wallShape = new BoxShape((Real)0.2, 10, 10);
        wall.AddShape(wallShape);
        wall.Position = new JVector((Real)(-0.1), 0, 0);
        wall.MotionType = MotionType.Static;
        wall.Friction = wall.Restitution = 0;

        var body = world.CreateRigidBody();
        var shape = new BoxShape(1, 1, (Real)0.5);
        body.AddShape(shape);
        body.SetMassInertia(JSymmetricMatrix.Identity, 1);
        body.Position = JVector.UnitX;
        body.Orientation = JQuaternion.CreateRotationZ((Real)0.3);
        body.Velocity = new JVector(-100, 0, 0);
        body.AngularVelocity = new JVector(0, 0, (Real)initialSpin);
        body.Damping = (0, 0);
        body.Friction = body.Restitution = 0;
        body.EnableCcd = true;

        const Real dt = (Real)0.01;
        JVector velocity = body.Velocity, spin = body.AngularVelocity;
        var status = NarrowPhase.Sweep(wallShape, shape, wall.Orientation, body.Orientation,
            wall.Position, body.Position, JVector.Zero, velocity, JVector.Zero, spin,
            8, 1, dt, out _, out _, out _, out Real impactTime);
        Assert.That(status, Is.EqualTo(NarrowPhase.SweepStatus.Hit));

        bool generated = false;
        JVector normal = default, offset = default;
        Real target = 0;
        world.PreSubStep += step =>
        {
            Assert.That(world.GetArbiter(wallShape.ShapeId, shape.ShapeId, out var arbiter), Is.True);
            ref ContactData manifold = ref arbiter!.Handle.Data;
            var point = manifold.Contact0;
            normal = manifold.Normal;
            offset = point.RelativePosition2;
            JVector onWall = wall.Position + JVector.Transform(point.Position1, wall.Orientation);
            JVector onBox = body.Position + JVector.Transform(point.Position2, body.Orientation);
            Real separation = JVector.Dot(onBox - onWall, normal);
            Assert.That(separation, Is.GreaterThan((Real)0.1), "The contact must be generated before overlap.");
            Assert.That((offset % normal).Length(), Is.GreaterThan((Real)0.1), "The impulse must act off-center.");
            // Translation can use the whole gap. Rotation also limits travel
            // to what the incoming normal speed at impact covers before the hit.
            Real travel = separation;
            if (initialSpin != 0)
            {
                Real approach = -JVector.Dot(velocity + spin % offset, normal);
                travel = MathR.Min(travel, approach * impactTime);
            }
            target = -travel * step.InverseStepDt * world.ContactSettings.CcdRelaxationFactor;
            generated = true;
        };

        world.Step(dt);

        Assert.That(generated, Is.True);
        Assert.That((body.AngularVelocity - new JVector(0, 0, (Real)initialSpin)).Length(), Is.GreaterThan(1));
        // Check velocity at the contact using the offset held fixed during the solve.
        Real closingVelocity = JVector.Dot(body.Velocity + body.AngularVelocity % offset, normal);
        Assert.That(closingVelocity, Is.EqualTo(target).Within(100 * Tolerance));
    }

    [TestCase(0.1, -0.9)]
    [TestCase(0.005, 10.0)]
    public void SeparatedContact_UsesCcdBiasThreshold(
        double gap, double target)
    {
        using var world = new World();
        var body = world.CreateRigidBody();
        body.AddShape(new SphereShape(0.25f));
        body.SetMassInertia(1);
        body.Position = new JVector((Real)gap, 0, 0);
        body.Velocity = new JVector(-10, 0, 0);

        ContactData contact = default;
        contact.Init(world.NullBody, body);
        contact.Friction = 0;
        contact.Restitution = 1;
        contact.AddContact(JVector.Zero, body.Position, JVector.UnitX);
        contact.ResetMode();

        Assert.That(contact.Contact0.Bias, Is.EqualTo(10));

        contact.PrepareForIteration(new TimeStep((Real)1.0 / 10));

        Assert.That(contact.Contact0.Bias, Is.EqualTo((Real)target).Within(Tolerance));
        Assert.That(contact.Contact0.PenaltyBias, Is.Zero);

        contact.Iterate(true);

        Assert.That(body.Velocity.X, Is.EqualTo((Real)target).Within(Tolerance));

        contact.Iterate(false);

        Assert.That(body.Velocity.X, Is.EqualTo((Real)target).Within(Tolerance));
    }

    [TestCase(0.11, 0.5, 1.0)]
    [TestCase(0.61, 0.5, 1.2)]
    [TestCase(0.11, 0.0, 0.2)]
    public void ContactTargets_PreserveRestitutionAndRemoveOnlyPositionBias(
        double penetration, double restitution, double solveTarget)
    {
        using var world = new World();
        var body = world.CreateRigidBody();
        body.AddShape(new SphereShape(0.25f));
        body.SetMassInertia(1);
        body.Position = new JVector(-(Real)penetration, 0, 0);
        body.Velocity = new JVector(-2, 0, 0);

        ContactData contact = default;
        contact.Init(world.NullBody, body);
        contact.Friction = 0;
        contact.Restitution = (Real)restitution;
        contact.AddContact(JVector.Zero, body.Position, JVector.UnitX);
        contact.ResetMode();

        contact.PrepareForIteration(new TimeStep((Real)1.0 / 10));

        Assert.That(contact.Contact0.PenaltyBias, Is.GreaterThan(0));

        contact.Iterate(true);

        Assert.That(body.Velocity.X, Is.EqualTo((Real)solveTarget).Within(Tolerance));

        contact.Iterate(false);

        Assert.That(body.Velocity.X, Is.EqualTo((Real)(2 * restitution)).Within(Tolerance));
    }

    [TestCase(1.0, 0.0)]
    [TestCase(0.1, 0.4)]
    public void RestitutionThreshold_DecidesWhetherSlowImpactsBounce(double threshold, double bounce)
    {
        using var world = new World();
        var body = world.CreateRigidBody();
        body.AddShape(new SphereShape(0.25f));
        body.SetMassInertia(1);
        body.Position = new JVector(-0.25f, 0, 0);
        body.Velocity = new JVector(-0.5f, 0, 0);

        ContactData contact = default;
        contact.Init(world.NullBody, body);
        contact.Friction = 0;
        contact.Restitution = (Real)0.8;

        // The contact reads the world settings when it is prepared, so a change after Init is seen.
        world.ContactSettings.RestitutionThreshold = (Real)threshold;
        Assert.That(contact.Settings.RestitutionThreshold, Is.EqualTo((Real)threshold));

        contact.AddContact(JVector.Zero, body.Position, JVector.UnitX);
        contact.ResetMode();

        contact.PrepareForIteration(new TimeStep((Real)1.0 / 10));

        contact.Iterate(false);

        Assert.That(body.Velocity.X, Is.EqualTo((Real)bounce).Within(Tolerance));
    }

    [Test]
    public void ContactSettings_StartAtDefaults_AndCanBeReset()
    {
        using var world = new World();
        ContactSettings defaults = ContactSettings.Default;

        Assert.That(world.ContactSettings.MaximumBias, Is.EqualTo(defaults.MaximumBias));
        Assert.That(world.ContactSettings.BiasFactor, Is.EqualTo(defaults.BiasFactor));
        Assert.That(world.ContactSettings.AllowedPenetration, Is.EqualTo(defaults.AllowedPenetration));
        Assert.That(world.ContactSettings.BreakThreshold, Is.EqualTo(defaults.BreakThreshold));
        Assert.That(world.ContactSettings.RestitutionThreshold, Is.EqualTo(defaults.RestitutionThreshold));
        Assert.That(world.ContactSettings.CcdRelaxationFactor, Is.EqualTo(defaults.CcdRelaxationFactor));

        world.ContactSettings.CcdRelaxationFactor = (Real)0.5;
        Assert.That(world.ContactSettings.CcdRelaxationFactor, Is.EqualTo((Real)0.5));

        world.ContactSettings = ContactSettings.Default;
        Assert.That(world.ContactSettings.CcdRelaxationFactor, Is.EqualTo(defaults.CcdRelaxationFactor));
    }

    [Test]
    public void ContactSettings_ThrowAfterDispose()
    {
        var world = new World();
        world.Dispose();
        Assert.That(() => world.ContactSettings.BiasFactor, Throws.TypeOf<ObjectDisposedException>());
    }

    [Test]
    public void SkipWarmStart_AffectsOnlyTheNextPreparation()
    {
        using var world = new World();
        var body = world.CreateRigidBody();
        body.AddShape(new SphereShape(0.25f));
        body.SetMassInertia(1);
        body.Position = new JVector(-2, 0, 0);
        body.Velocity = new JVector(400, 0, 0);

        ContactData contact = default;
        contact.Init(body, world.NullBody);
        contact.Friction = contact.Restitution = 0;
        contact.AddContact(new JVector(-1.75f, 0, 0), new JVector(-0.05f, 0, 0), JVector.UnitX);
        contact.ResetMode();

        void Prepare()
        {
            contact.PrepareForIteration(new TimeStep((Real)1.0 / 100));
        }

        Prepare();
        contact.Iterate(false);
        Assert.That(contact.Contact0.Impulse, Is.GreaterThan(0));
        JVector velocity = body.Velocity;
        Real impulse = contact.Contact0.Impulse;

        contact.SkipWarmStart();
        Prepare();

        Assert.That(body.Velocity, Is.EqualTo(velocity));
        Assert.That(contact.Contact0.Impulse, Is.EqualTo(impulse));
        Assert.That(contact.Contact0.Flag & ContactData.Contact.Flags.SkipWarmStart,
            Is.EqualTo((ContactData.Contact.Flags)0));

        Prepare();
        Assert.That(body.Velocity, Is.Not.EqualTo(velocity));
    }

    [TestCase]
    public void BeginCollide_FiresOnce_WhenBodiesStartTouching()
    {
        var world = new World(null);
        world.Gravity = JVector.Zero;

        var bodyA = world.CreateRigidBody();
        bodyA.AddShape(new SphereShape(1));

        var bodyB = world.CreateRigidBody();
        bodyB.AddShape(new SphereShape(1));
        bodyB.Position = new JVector(1.5f, 0, 0);

        int beginA = 0, beginB = 0;
        bodyA.BeginCollide += _ => beginA++;
        bodyB.BeginCollide += _ => beginB++;

        world.Step(1f / 60f);

        Assert.That(beginA, Is.EqualTo(1));
        Assert.That(beginB, Is.EqualTo(1));
        Assert.That(bodyA.Contacts, Has.Count.EqualTo(1));
        Assert.That(bodyB.Contacts, Has.Count.EqualTo(1));
        Assert.That(bodyA.Connections, Does.Contain(bodyB));
        Assert.That(bodyB.Connections, Does.Contain(bodyA));
        world.Dispose();
    }

    private static (World world, RigidBody floor) CreateFloorWorld(IParallelExecutor? executor)
    {
        var world = new World(executor) { Gravity = JVector.Zero };
        var floor = world.CreateRigidBody();
        floor.AddShape(new BoxShape(20, 1, 20));
        floor.Position = new JVector(0, -0.5f, 0);
        floor.MotionType = MotionType.Static;
        return (world, floor);
    }

    private static RigidBody AddSphereOnFloor(World world, Real x)
    {
        var sphere = world.CreateRigidBody();
        sphere.AddShape(new SphereShape(0.5f));
        sphere.Position = new JVector(x, 0.45f, 0);
        return sphere;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BeginCollide_CustomFrictionMixing_AffectsFirstImpact(bool multiThread)
    {
        var (world, floor) = CreateFloorWorld(multiThread ? JitterThreadPool.Shared : null);
        using (world)
        {
            var sphere = AddSphereOnFloor(world, -2);
            var control = AddSphereOnFloor(world, 2);
            floor.Friction = (Real)0.25;
            sphere.Friction = control.Friction = 1;
            sphere.Damping = control.Damping = (0, 0);
            const Real slidingSpeed = 20;
            sphere.Velocity = control.Velocity = new JVector(slidingSpeed, -4, 0);

            sphere.BeginCollide += arbiter =>
            {
                arbiter.Handle.Data.Friction = MathR.Sqrt(arbiter.Body1.Friction * arbiter.Body2.Friction);
            };

            world.Step(1f / 60f);

            // Both spheres keep sliding, so the horizontal speed drops by 4 times the friction coefficient.
            Assert.That(sphere.Velocity.X, Is.EqualTo(slidingSpeed - 2).Within(slidingSpeed * Tolerance));
            Assert.That(control.Velocity.X, Is.EqualTo(slidingSpeed - 4).Within(slidingSpeed * Tolerance));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BeginCollide_CustomRestitutionMixing_AffectsFirstImpact(bool multiThread)
    {
        var (world, floor) = CreateFloorWorld(multiThread ? JitterThreadPool.Shared : null);
        using (world)
        {
            var sphere = AddSphereOnFloor(world, -2);
            var control = AddSphereOnFloor(world, 2);
            floor.Restitution = (Real)0.25;
            sphere.Restitution = control.Restitution = (Real)0.75;
            sphere.Damping = control.Damping = (0, 0);
            sphere.Velocity = control.Velocity = new JVector(0, -4, 0);

            sphere.BeginCollide += arbiter =>
            {
                arbiter.Handle.Data.Restitution = (arbiter.Body1.Restitution + arbiter.Body2.Restitution) / 2;
            };

            world.Step(1f / 60f);

            Assert.That(sphere.Velocity.Y, Is.EqualTo(2).Within(Tolerance));
            Assert.That(control.Velocity.Y, Is.EqualTo(3).Within(Tolerance));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CollideEvents_InDeterministicMode_FollowTheOrderOfTheArbiterKeys(bool multiThread)
    {
        var (world, floor) = CreateFloorWorld(multiThread ? JitterThreadPool.Shared : null);
        using (world)
        {
            world.SolveMode = SolveMode.Deterministic;

            List<RigidBody> spheres = [];
            for (int i = 0; i < 48; i++)
            {
                var sphere = world.CreateRigidBody();
                sphere.AddShape(new SphereShape(0.5f));
                sphere.Position = new JVector(i % 12 * 1.5f - 8, 0.45f, i / 12 * 1.5f - 2);
                spheres.Add(sphere);
            }

            List<(ulong, ulong)> begun = [], ended = [];
            floor.BeginCollide += arbiter => begun.Add((arbiter.Handle.Data.Key.Key1, arbiter.Handle.Data.Key.Key2));
            floor.EndCollide += arbiter => ended.Add((arbiter.Handle.Data.Key.Key1, arbiter.Handle.Data.Key.Key2));

            world.Step(1f / 60f);

            // All contacts end in the same step.
            foreach (var sphere in spheres) sphere.Position += new JVector(0, 5, 0);
            for (int i = 0; i < 3; i++) world.Step(1f / 60f);

            Assert.That(begun, Has.Count.EqualTo(spheres.Count));
            Assert.That(ended, Has.Count.EqualTo(spheres.Count));
            Assert.That(begun, Is.Ordered);
            Assert.That(ended, Is.Ordered);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BeginCollide_RemovingTheBodyInTheHandler_LeavesTheWorldConsistent(bool multiThread)
    {
        var (world, floor) = CreateFloorWorld(multiThread ? JitterThreadPool.Shared : null);
        using (world)
        {
            var sphere = AddSphereOnFloor(world, 0);
            sphere.BeginCollide += _ => world.Remove(sphere);

            Assert.DoesNotThrow(() => world.Step(1f / 60f));
            Assert.That(sphere.IsValid, Is.False);
            Assert.That(floor.Contacts, Is.Empty);
            Assert.DoesNotThrow(() => world.Step(1f / 60f));
        }
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void BeginCollide_RemovingTheArbiterInEitherHandler_LeavesTheWorldConsistent(
        bool multiThread, bool inFirstHandler)
    {
        var (world, floor) = CreateFloorWorld(multiThread ? JitterThreadPool.Shared : null);
        using (world)
        {
            var sphere = AddSphereOnFloor(world, 0);
            int begins = 0;
            void Handler(RigidBody self, Arbiter arbiter)
            {
                begins++;
                if ((inFirstHandler ? arbiter.Body1 : arbiter.Body2) == self) world.Remove(arbiter);
            }

            floor.BeginCollide += arbiter => Handler(floor, arbiter);
            sphere.BeginCollide += arbiter => Handler(sphere, arbiter);

            Assert.DoesNotThrow(() => world.Step(1f / 60f));
            Assert.That(floor.Contacts, Is.Empty);
            Assert.That(sphere.Contacts, Is.Empty);
            Assert.That(begins, Is.EqualTo(inFirstHandler ? 1 : 2));

            Assert.DoesNotThrow(() => world.Step(1f / 60f));
            Assert.DoesNotThrow(() => world.Remove(sphere));
            Assert.DoesNotThrow(() => world.Step(1f / 60f));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BeginCollide_RemovingBody2InBody1Handler_SkipsItsOtherQueuedCollisions(bool multiThread)
    {
        using var world = new World(multiThread ? JitterThreadPool.Shared : null) { Gravity = JVector.Zero };
        var first = world.CreateRigidBody();
        var second = world.CreateRigidBody();
        var third = world.CreateRigidBody();
        world.GetOrCreateArbiter(100, 101, first, second, out var current);
        world.RegisterContact(current, JVector.Zero, JVector.Zero, JVector.UnitY);
        world.GetOrCreateArbiter(200, 201, second, third, out var later);
        world.RegisterContact(later, JVector.Zero, JVector.Zero, JVector.UnitY);
        world.GetOrCreateArbiter(300, 301, first, third, out var survivor);
        world.RegisterContact(survivor, JVector.Zero, JVector.Zero, JVector.UnitY);

        int firstBegins = 0, secondBegins = 0, thirdBegins = 0;
        first.BeginCollide += arbiter =>
        {
            firstBegins++;
            if (arbiter != current) return;
            Assert.That(arbiter.Body1, Is.SameAs(first));
            Assert.That(arbiter.Body2, Is.SameAs(second));
            world.Remove(arbiter.Body2);
        };
        second.BeginCollide += _ => secondBegins++;
        third.BeginCollide += _ => thirdBegins++;

        world.Step(1f / 60f);

        Assert.That(firstBegins, Is.EqualTo(2));
        Assert.That(secondBegins, Is.Zero);
        Assert.That(thirdBegins, Is.EqualTo(1));
        Assert.That(first.IsValid, Is.True);
        Assert.That(second.IsValid, Is.False);
        Assert.That(third.IsValid, Is.True);
        Assert.That(first.Contacts.Single(), Is.SameAs(survivor));
        Assert.That(third.Contacts.Single(), Is.SameAs(survivor));
        Assert.That(first.Connections, Does.Not.Contain(second));
        Assert.That(third.Connections, Does.Not.Contain(second));
        Assert.DoesNotThrow(() => world.Step(1f / 60f));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BeginCollide_RemovingOneArbiter_StillLinksAndReportsTheOthers(bool multiThread)
    {
        var (world, floor) = CreateFloorWorld(multiThread ? JitterThreadPool.Shared : null);
        using (world)
        {
            var first = AddSphereOnFloor(world, -3);
            var second = AddSphereOnFloor(world, 3);
            bool removed = false;
            int survivorBegins = 0;
            floor.BeginCollide += arbiter =>
            {
                if (removed) return;
                removed = true;
                world.Remove(arbiter);
            };
            first.BeginCollide += _ => survivorBegins++;
            second.BeginCollide += _ => survivorBegins++;

            world.Step(1f / 60f);

            RigidBody survivor = first.Contacts.Count == 1 ? first : second;
            RigidBody other = survivor == first ? second : first;
            Assert.That(survivor.Contacts, Has.Count.EqualTo(1));
            Assert.That(other.Contacts, Is.Empty);
            Assert.That(floor.Contacts, Has.Count.EqualTo(1));
            Assert.That(survivorBegins, Is.EqualTo(1));

            Assert.DoesNotThrow(() => world.Remove(survivor));
            Assert.That(floor.Contacts, Is.Empty);
            Assert.DoesNotThrow(() => world.Step(1f / 60f));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BeginCollide_RecreatingTheSameContact_SkipsTheRemovedNotification(bool multiThread)
    {
        using var world = new World(multiThread ? JitterThreadPool.Shared : null) { Gravity = JVector.Zero };
        var first = world.CreateRigidBody();
        var second = world.CreateRigidBody();
        world.GetOrCreateArbiter(100, 101, first, second, out var original);
        world.RegisterContact(original, JVector.Zero, JVector.Zero, JVector.UnitY);

        Arbiter? replacement = null;
        int firstBegins = 0, secondBegins = 0;
        first.BeginCollide += arbiter =>
        {
            firstBegins++;
            if (firstBegins != 1) return;
            world.Remove(arbiter);
            world.GetOrCreateArbiter(100, 101, first, second, out replacement);
            world.RegisterContact(replacement, JVector.Zero, JVector.Zero, JVector.UnitY);
        };
        second.BeginCollide += _ => secondBegins++;

        world.Step(1f / 60f);

        Assert.That(firstBegins, Is.EqualTo(2));
        Assert.That(secondBegins, Is.EqualTo(1));
        Assert.That(first.Contacts.Single(), Is.SameAs(replacement));
        Assert.That(second.Contacts.Single(), Is.SameAs(replacement));

        world.Step(1f / 60f);
        Assert.That(firstBegins, Is.EqualTo(2));
        Assert.That(secondBegins, Is.EqualTo(1));
        world.Remove(first);
        Assert.That(second.Contacts, Is.Empty);
        Assert.That(second.Connections, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BeginCollide_RecreatingALaterContact_ReportsTheReplacementOnlyOnce(bool multiThread)
    {
        using var world = new World(multiThread ? JitterThreadPool.Shared : null) { Gravity = JVector.Zero };
        var first = world.CreateRigidBody();
        var second = world.CreateRigidBody();
        var third = world.CreateRigidBody();
        world.GetOrCreateArbiter(100, 101, first, second, out var current);
        world.RegisterContact(current, JVector.Zero, JVector.Zero, JVector.UnitY);
        world.GetOrCreateArbiter(200, 201, first, third, out var later);
        world.RegisterContact(later, JVector.Zero, JVector.Zero, JVector.UnitY);

        Arbiter? replacement = null;
        int firstBegins = 0, secondBegins = 0, thirdBegins = 0;
        first.BeginCollide += arbiter =>
        {
            firstBegins++;
            if (arbiter != current) return;
            world.Remove(later);
            world.GetOrCreateArbiter(200, 201, first, third, out replacement);
            world.RegisterContact(replacement, JVector.Zero, JVector.Zero, JVector.UnitY);
        };
        second.BeginCollide += _ => secondBegins++;
        third.BeginCollide += _ => thirdBegins++;

        world.Step(1f / 60f);

        Assert.That(firstBegins, Is.EqualTo(2));
        Assert.That(secondBegins, Is.EqualTo(1));
        Assert.That(thirdBegins, Is.EqualTo(1));
        Assert.That(first.Contacts, Has.Count.EqualTo(2));
        Assert.That(third.Contacts.Single(), Is.SameAs(replacement));
        world.Remove(first);
        Assert.That(second.Contacts, Is.Empty);
        Assert.That(third.Contacts, Is.Empty);
        Assert.DoesNotThrow(() => world.Step(1f / 60f));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BeginCollide_ThrowingAfterRemoval_StillReturnsTheArbiterToThePool(bool multiThread)
    {
        using var world = new World(multiThread ? JitterThreadPool.Shared : null) { Gravity = JVector.Zero };
        var first = world.CreateRigidBody();
        var second = world.CreateRigidBody();
        world.GetOrCreateArbiter(100, 101, first, second, out var original);
        world.RegisterContact(original, JVector.Zero, JVector.Zero, JVector.UnitY);

        Action<Arbiter> handler = arbiter =>
        {
            world.Remove(arbiter);
            throw new InvalidOperationException("Callback failed.");
        };
        first.BeginCollide += handler;
        Assert.Throws<InvalidOperationException>(() => world.Step(1f / 60f));
        first.BeginCollide -= handler;

        Assert.That(first.Contacts, Is.Empty);
        Assert.That(second.Contacts, Is.Empty);
        world.GetOrCreateArbiter(200, 201, first, second, out var replacement);
        Assert.That(replacement, Is.SameAs(original));
        world.RegisterContact(replacement, JVector.Zero, JVector.Zero, JVector.UnitY);

        int begins = 0;
        first.BeginCollide += _ => begins++;
        second.BeginCollide += _ => begins++;
        world.Step(1f / 60f);
        Assert.That(begins, Is.EqualTo(2));
        Assert.That(first.Contacts.Single(), Is.SameAs(replacement));
        Assert.That(second.Contacts.Single(), Is.SameAs(replacement));
    }

    [TestCase]
    public void EndCollide_FiresOnce_WhenBodiesSeparate()
    {
        var world = new World(null);
        world.Gravity = JVector.Zero;

        var bodyA = world.CreateRigidBody();
        bodyA.AddShape(new SphereShape(1));

        var bodyB = world.CreateRigidBody();
        bodyB.AddShape(new SphereShape(1));
        bodyB.Position = new JVector(1.5f, 0, 0);

        int endA = 0, endB = 0;
        bodyA.EndCollide += _ => endA++;
        bodyB.EndCollide += _ => endB++;

        world.Step(1f / 60f);
        bodyB.Position = new JVector(5, 0, 0);
        world.Step(1f / 60f);
        world.Step(1f / 60f);

        Assert.That(endA, Is.EqualTo(1));
        Assert.That(endB, Is.EqualTo(1));
        Assert.That(bodyA.Contacts, Is.Empty);
        Assert.That(bodyB.Contacts, Is.Empty);
        Assert.That(bodyA.Connections, Does.Not.Contain(bodyB));
        Assert.That(bodyB.Connections, Does.Not.Contain(bodyA));
        world.Dispose();
    }

    [TestCase]
    public void RemovingBody_InContact_CleansOtherBodyContactsAndConnections()
    {
        var world = new World(null);
        world.Gravity = JVector.Zero;

        var bodyA = world.CreateRigidBody();
        bodyA.AddShape(new SphereShape(1));

        var bodyB = world.CreateRigidBody();
        bodyB.AddShape(new SphereShape(1));
        bodyB.Position = new JVector(1.5f, 0, 0);

        world.Step(1f / 60f);
        Assert.That(bodyA.Contacts, Has.Count.EqualTo(1));

        world.Remove(bodyB);

        Assert.That(bodyA.Contacts, Is.Empty);
        Assert.That(bodyA.Connections, Is.Empty);
        world.Dispose();
    }

    [TestCase]
    public void MovingBody_ClearsCachedContactState()
    {
        using var world = new World(null);
        world.Gravity = JVector.Zero;

        var bodyA = world.CreateRigidBody();
        bodyA.AddShape(new SphereShape(1));

        var bodyB = world.CreateRigidBody();
        bodyB.AddShape(new SphereShape(1));
        bodyB.Position = new JVector(1.5f, 0, 0);

        world.Step(1f / 60f);

        Arbiter arbiter = bodyA.Contacts.Single();
        Assert.That(arbiter.Handle.Data.UsageMask & ContactData.MaskContactAll, Is.Not.EqualTo(0u));

        bodyB.Position = new JVector(1.4f, 0, 0);

        Assert.That(arbiter.Handle.Data.UsageMask & ContactData.MaskContactAll, Is.EqualTo(0u));

        world.Step(1f / 60f);

        Assert.That(bodyA.Contacts, Has.Count.EqualTo(1));
        Assert.That(arbiter.Handle.Data.UsageMask & ContactData.MaskContactAll, Is.Not.EqualTo(0u));
    }
}
