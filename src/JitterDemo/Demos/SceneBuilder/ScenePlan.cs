using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Jitter2.LinearMath;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo.SceneBuilder;

internal enum Primitive { Box, Sphere, Cylinder, Capsule }

// Restrict generated controls to movement keys and leave demo shortcuts alone.
internal enum SceneKey
{
    None, W = Keyboard.Key.W, S = Keyboard.Key.S, A = Keyboard.Key.A, D = Keyboard.Key.D,
    Q = Keyboard.Key.Q, E = Keyboard.Key.E, Z = Keyboard.Key.Z, X = Keyboard.Key.X,
    Up = Keyboard.Key.Up, Down = Keyboard.Key.Down, Left = Keyboard.Key.Left, Right = Keyboard.Key.Right
}

internal sealed record ServoPlan(float Target, float Min, float Max);

internal sealed record PartPlan(Primitive Shape, float[] Size, float[] Offset, float[] Rotation,
    int Count, float[] RotationStep);

internal sealed record RepeatPlan(int Count, float[] Step);

internal sealed record BodyPlan(string Id, Primitive Shape, float[] Size, float[] Position,
    float[] Rotation, float[] Velocity, float[] AngularVelocity, float Mass, float Friction,
    float Restitution, string Color)
{
    public PartPlan[] Parts { get; init; } = [];
    public RepeatPlan[] Repeats { get; init; } = [];
}

internal sealed record HingePlan(string A, string B, float[] Anchor, float[] Axis)
{
    public float MotorSpeed { get; init; }
    public float MaxTorque { get; init; }
    public ServoPlan? Servo { get; init; }
    public SceneKey PositiveKey { get; init; }
    public SceneKey NegativeKey { get; init; }
    public string ControlLabel { get; init; } = "";
    public bool IgnoreCollision { get; init; }
}

internal sealed record SpringPlan(float RestLength, float Stiffness, float Damping);

internal sealed record DistancePlan(string A, string B, float[] AnchorA, float[] AnchorB)
{
    public SpringPlan? Spring { get; init; }
}

// This is the entire language available to a model. Export the same contract
// we deserialize so OpenAI and local servers stay in sync.
internal sealed record ScenePlan(float[] Gravity, BodyPlan[] Bodies, HingePlan[] Hinges, DistancePlan[] Distances)
{
    internal const int MaxBodies = 256;
    internal const int MaxJoints = 64;
    internal const int MaxShapesPerBody = 64;
    internal const int MaxShapes = 1024;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Strict)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters =
        {
            new JsonStringEnumConverter<Primitive>(JsonNamingPolicy.CamelCase, allowIntegerValues: false),
            new JsonStringEnumConverter<SceneKey>(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
        }
    };

    // Keep repeated groups compact when copying or asking for a revision.
    private BodyPlan[]? Templates { get; init; }

    private static readonly JsonSerializerOptions IndentedOptions = new(Options) { WriteIndented = true };

    internal string ToJson(bool indented = false) =>
        JsonSerializer.Serialize(this with { Bodies = Templates ?? Bodies }, indented ? IndentedOptions : Options);

    internal static readonly JsonNode Schema = Options.GetJsonSchemaAsNode(typeof(ScenePlan), new()
    {
        TreatNullObliviousAsNonNullable = true,
        TransformSchemaNode = (_, node) =>
        {
            if (node is not JsonObject obj) return node;
            if (obj.ContainsKey("enum")) obj["type"] = "string";
            // Strict structured output requires every property, even fields with
            // defaults that let us read older plans from unstructured models.
            if (obj["properties"] is JsonObject properties)
                obj["required"] = new JsonArray(properties.Select(p => JsonValue.Create(p.Key)).ToArray());
            return node;
        }
    });

    internal static ScenePlan Parse(string json)
    {
        var scene = JsonSerializer.Deserialize<ScenePlan>(json, Options) ??
                    throw new InvalidDataException("Scene JSON cannot be null.");
        return scene.ExpandAndValidate();
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }

    internal static JVector Vector(float[] values) => new(values[0], values[1], values[2]);

    private static void CheckVector(float[] v, float limit)
    {
        Require(v.Length == 3 && Array.TrueForAll(v, x => MathF.Abs(x) <= limit),
            "A vector has missing or out-of-range coordinates. Try a smaller scene.");
    }

    internal static Vector3 Tint(string color)
    {
        if (color.Length != 7 || color[0] != '#' ||
            !int.TryParse(color.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
            throw new InvalidDataException("A body color must be a six-digit hex color.");
        return new Vector3((rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
    }

    private static void CheckShape(Primitive shape, float[] size)
    {
        Require(size.Length == 3 && Array.TrueForAll(size, x => MathF.Abs(x) <= 30),
            "Use three size values with dimensions up to 30 m. The floor is already provided.");
        Require(size[0] >= 0.05f && (shape == Primitive.Sphere || size[1] >= 0.05f) &&
                (shape != Primitive.Box || size[2] >= 0.05f), "Body dimensions must be 0.05–30.");
    }

    // Expand each axis over the preceding group. Check the product before
    // allocating copies, even if the request contains very large counts.
    private static void AddInstances(BodyPlan body, List<BodyPlan> bodies)
    {
        int first = bodies.Count;
        bodies.Add(body.Repeats.Length == 0 ? body : body with { Repeats = [] });
        foreach (var repeat in body.Repeats)
        {
            if (repeat == null) throw new InvalidDataException("Missing repeat.");
            int group = bodies.Count - first;
            Require(repeat.Count >= 2 && repeat.Count <= (MaxBodies - first) / group,
                $"Each repeat needs at least 2 instances. Use at most {MaxBodies} bodies in total.");
            CheckVector(repeat.Step, 100);
            JVector step = Vector(repeat.Step);
            Require(step.LengthSquared() > 0, "A repeat needs a nonzero step.");
            for (int i = 1; i < repeat.Count; i++)
            for (int j = 0; j < group; j++)
            {
                var position = Vector(bodies[first + j].Position) + step * i;
                bodies.Add(bodies[first] with
                {
                    Id = $"{body.Id}_{bodies.Count - first}",
                    Position = [position.X, position.Y, position.Z]
                });
            }
        }
    }

    // Validate the entire plan before the playground clears its current world.
    internal ScenePlan ExpandAndValidate()
    {
        Require(Bodies.Length is >= 1 and <= MaxBodies && Hinges.Length + Distances.Length <= MaxJoints,
            $"Use 1–{MaxBodies} bodies and at most {MaxJoints} joints.");
        CheckVector(Gravity, 50);
        var bodies = new List<BodyPlan>();
        int shapeCount = 0;
        foreach (var b in Bodies)
        {
            if (b == null) throw new InvalidDataException("Missing body.");
            Require(!string.IsNullOrWhiteSpace(b.Id) && b.Id.Length <= 64 && !b.Id.Any(char.IsControl),
                "Use a single-line ID of at most 64 characters for each body.");
            Require(bodies.Count < MaxBodies, $"Use at most {MaxBodies} bodies after repetition.");
            CheckVector(b.Position, 50);
            CheckVector(b.Rotation, 360);
            CheckVector(b.Velocity, 50);
            CheckVector(b.AngularVelocity, 30);
            CheckShape(b.Shape, b.Size);
            Require(b.Mass is 0 or >= 0.01f and <= 1000 && b.Friction is >= 0 and <= 2 &&
                    b.Restitution is >= 0 and <= 1, "Invalid mass, friction or restitution.");
            Tint(b.Color);
            int shapes = 1;
            foreach (var part in b.Parts)
            {
                if (part == null) throw new InvalidDataException("Missing compound part.");
                Require(part.Count >= 1 && part.Count <= MaxShapesPerBody - shapes,
                    $"Use 1–{MaxShapesPerBody} shapes per body including the base.");
                shapes += part.Count;
                CheckShape(part.Shape, part.Size);
                CheckVector(part.Offset, 50);
                CheckVector(part.Rotation, 360);
                CheckVector(part.RotationStep, 360);
                Require(part.Count == 1 || Vector(part.RotationStep).LengthSquared() > 0,
                    "Repeated parts need a rotation step.");
            }
            int first = bodies.Count;
            AddInstances(b, bodies);
            shapeCount += (bodies.Count - first) * shapes;
            Require(shapeCount <= MaxShapes, $"Use at most {MaxShapes} shapes after repetition.");
        }

        var dynamicBodies = new Dictionary<string, bool>(StringComparer.Ordinal) { ["world"] = false };
        foreach (var b in bodies)
        {
            Require(b.Id.Length <= 64 && dynamicBodies.TryAdd(b.Id, b.Mass > 0),
                "Every instance needs a unique short ID. The ID 'world' is reserved.");
            CheckVector(b.Position, 50);
        }

        void CheckPair(string a, string b)
        {
            Require(a != b && dynamicBodies.TryGetValue(a, out bool first) &&
                    dynamicBodies.TryGetValue(b, out bool second) && (first || second),
                "Each joint must connect two different, known bodies with at least one dynamic body.");
        }

        foreach (var h in Hinges)
        {
            if (h == null) throw new InvalidDataException("Missing hinge.");
            Require(h.ControlLabel.Length <= 48 && !h.ControlLabel.Any(char.IsControl),
                "Use a single-line control label of at most 48 characters.");
            CheckPair(h.A, h.B);
            CheckVector(h.Anchor, 50);
            CheckVector(h.Axis, 1);
            Require(Vector(h.Axis).LengthSquared() > 0.0001f, "A hinge axis cannot be zero.");
            Require(MathF.Abs(h.MotorSpeed) <= 30 && h.MaxTorque is >= 0 and <= 10000 &&
                    (h.MotorSpeed == 0 || h.MaxTorque > 0), "Use motor speed ±30 rad/s and positive torque up to 10000 Nm.");
            if (h.Servo is { } servo)
            {
                Require(h.MaxTorque > 0 && servo.Min >= -179 && servo.Max <= 179 &&
                        servo.Min <= servo.Target && servo.Target <= servo.Max,
                    "Servos need positive torque and a target within their range of −179 to 179 degrees.");
            }
            if (h.PositiveKey != SceneKey.None || h.NegativeKey != SceneKey.None)
            {
                Require(Enum.IsDefined(h.PositiveKey) && Enum.IsDefined(h.NegativeKey) &&
                        h.PositiveKey != SceneKey.None && h.NegativeKey != SceneKey.None &&
                        h.PositiveKey != h.NegativeKey && h.MotorSpeed != 0,
                    "A keyboard drive needs two different keys and a nonzero speed.");
            }
        }
        foreach (var d in Distances)
        {
            if (d == null) throw new InvalidDataException("Missing distance joint.");
            CheckPair(d.A, d.B);
            CheckVector(d.AnchorA, 50);
            CheckVector(d.AnchorB, 50);
            Require((Vector(d.AnchorA) - Vector(d.AnchorB)).LengthSquared() > 0.0001f,
                "A distance joint needs two distinct anchors.");
            if (d.Spring is { } spring)
            {
                Require(spring.RestLength is >= 0 and <= 100, "Use a spring rest length of 0–100 m.");
                Require(spring.Stiffness is >= 0 and <= 100000 && spring.Damping is >= 0 and <= 10000 &&
                        (spring.Stiffness >= 0.01f || spring.Damping >= 0.01f),
                    "Use stiffness 0–100000 N/m and damping 0–10000 N·s/m. At least one must reach 0.01.");
            }
        }
        return this with { Templates = Templates ?? Bodies, Bodies = bodies.ToArray() };
    }
}
