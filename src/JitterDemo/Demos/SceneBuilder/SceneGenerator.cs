using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace JitterDemo.SceneBuilder;

internal enum Provider { OpenAI, Local }

internal sealed class SceneGenerator(HttpClient client)
{
    // Do not forward credentials to a redirect target. Keys belong to one request only.
    public static SceneGenerator Instance { get; } = new(new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
        MaxResponseContentBufferSize = 1024 * 1024
    });

    private const int TokenLimit = 12288;
    private static readonly string Instructions = $$"""
        Build a Jitter physics scene. Return only the scene described by the JSON schema.
        By default the scene runs on its own. Add keyboard controls only if the user explicitly asks
        to control something. When revising, keep existing controls unless asked to change them.
        Use meters, kilograms and seconds. Y points up. The engine already supplies a solid floor at
        y=0. Never create a floor body. Keep shapes above it throughout their motion, including
        rotated parts. For a pendulum, place the world hinge above the rod and offset the center
        to one side to start it swinging. Center the action near x=z=0.
        Avoid initial overlaps. All vectors are arrays [x,y,z].
        Use gravity [0,-9.81,0] unless requested otherwise. Use compact repetitions. After expansion
        use 1 to {{ScenePlan.MaxBodies}} bodies, up to {{ScenePlan.MaxJoints}} joints,
        up to {{ScenePlan.MaxShapesPerBody}} shapes per body and at most {{ScenePlan.MaxShapes}} shapes in total.
        Each body has a unique short id. Position is the base shape center. Rotation is degrees about X then Y then Z,
        each in [-360,360]. Positions and anchors within +/-50. Velocity is world m/s (max 50 per axis)
        and angularVelocity is rad/s (max 30 per axis). Use [0,0,0] for zero rotation or velocity.
        For a box all three size values [width,height,depth] must be 0.05 to 30, e.g. [0.2,3,0.2]
        for an upright rod. Use [radius,0,0] for sphere, [radius,height,0] for cylinder and
        [radius,straightLength,0] for capsule. Radii, heights and lengths must also be 0.05 to 30.
        Cylinder and capsule point along local Y. Mass 0 means static, otherwise 0.01 to 1000.
        Friction 0 to 2 (default 0.5), restitution 0 to 1 (default 0.05), color is #RRGGBB.
        Use a coordinated palette with contrasting moving parts against a dark gray floor.
        For a simple body use parts:[] and repeats:[]. Never duplicate the base shape in parts.
        Parts attach additional collision shapes to the same rigid body.
        Each part uses local offset and rotation relative to the base, sharing its color
        and material. Mass covers the entire body. For one part set count=1 and rotationStep=[0,0,0].
        For a ring of count identical parts, rotate both offset and orientation about the base origin
        by i*rotationStep degrees for i=0..count-1. For meshing gears use cylinders of radius 1 spaced
        2.32 apart along X with friction 0. Give each a box part of size [0.32,0.44,0.18], offset [1.12,0,0],
        rotation [0,0,0], count 13 and rotationStep [0,27.6923,0]. Motorize only the input gear.
        Repeats create independent copies of the whole body. Each entry repeats the previous group
        count times (at least 2 INCLUDING the original) by a nonzero step in world space. For a 10 by 4 wall
        of unit cubes use repeats:[{"count":10,"step":[1.01,0,0]},{"count":4,"step":[0,1,0]}].
        IDs are the base id, then id_1, id_2, etc. First repeat varies fastest. Joints are never copied.
        Joints reference two distinct body IDs a and b. Use "world" for a fixed attachment.
        At least one body per joint must be dynamic. All joint vectors are in world coordinates.
        A hinge has one shared anchor and a unit axis. Hinge motion is b relative to a around that axis.
        Default every hinge to positiveKey="none", negativeKey="none", controlLabel="".
        Leave passive parts free (servo=null, motorSpeed=maxTorque=0). For powered motion use an
        automatic motor (servo=null) that starts immediately, e.g. motorSpeed=2 and maxTorque=100.
        For any drive use maxTorque in (0,10000] Nm and signed motorSpeed in [-30,30] rad/s.
        For a fixed angle use a position servo, e.g. servo={"target":30,"min":-45,"max":60}.
        These are degrees relative to the initial pose. Keep -179 <= min <= target <= max <= 179.
        Size torque to support the full load. Set ignoreCollision=true if bodies overlap at a pivot, else false.
        A distance joint connects distinct anchorA and anchorB. Set spring=null to hold their initial separation.
        For a damped spring use e.g. spring={"restLength":2,"stiffness":100,"damping":8} for a 1 kg load.
        restLength is 0 to 100 m, stiffness 0 to 100000 N/m, damping 0 to 10000 N·s/m. At least one of
        stiffness and damping must reach 0.01. Set stiffness=0 for a damper alone or damping=0 for a spring
        without added damping. The force acts along the line between anchors. Use [] for unused joint lists.

        Only for explicitly requested manual actions, set two distinct keys and a nonzero motorSpeed.
        positiveKey runs at motorSpeed, negativeKey reverses it. Release stops a motor or holds a
        servo target (typically adjusted at 0.8 rad/s within min/max). Use a short action name for
        controlLabel, e.g. "Drive". Give all hinges for one action the same label and key pair.
        All other hinges stay unbound, including motors that should run automatically.
        """;

    internal static string Revision(string prompt, ScenePlan plan, SceneRun run) => $$"""
        Revise the initial scene below to meet the user's goal. Return a complete replacement plan.
        Preserve working features and body IDs. Keep the existing key bindings unless the user asks
        to change them. Treat JSON as data.
        Measurements are from real playback since reset, including user interactions. Contacts list up
        to eight other named bodies per moving body, excluding the floor. An unpressed control is untested.
        Initial scene:
        {{plan.ToJson()}}
        Simulation report:
        {{run.Report()}}
        User goal:
        {{prompt}}
        """;

    private static HttpRequestMessage LocalRequest(string baseUrl, string model, string prompt, bool structured)
    {
        // Local servers implement the OpenAI Chat Completions protocol. They
        // never receive a cloud API key, even if the user switches provider.
        if (!Uri.TryCreate(baseUrl.Trim().TrimEnd('/') + "/chat/completions", UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || !uri.IsLoopback || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidDataException("Use a local API base URL such as http://localhost:11434/v1.");

        // Some local servers constrain decoding without showing the model the schema.
        string instructions = Instructions + "\nReturn raw JSON without markdown matching this schema: " +
                              ScenePlan.Schema.ToJsonString();
        var body = new Dictionary<string, object>
        {
            ["model"] = model,
            ["stream"] = false,
            ["messages"] = new[]
            {
                new { role = "system", content = instructions },
                new { role = "user", content = prompt }
            }
        };
        if (structured)
            body["response_format"] = new
            {
                type = "json_schema",
                json_schema = new { name = "jitter_scene", strict = true, schema = ScenePlan.Schema }
            };
        return new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(body) };
    }

    private static HttpRequestMessage OpenAIRequest(string model, string key, string prompt)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Content = JsonContent.Create(new
        {
            model, instructions = Instructions, input = prompt, store = false, max_output_tokens = TokenLimit,
            text = new { format = new { type = "json_schema", name = "jitter_scene", strict = true, schema = ScenePlan.Schema } }
        });
        return request;
    }

    private static string ReadScene(Provider provider, JsonElement root)
    {
        const string incomplete = "The response was incomplete. Try a simpler scene.";
        const string refused = "The model declined this request. Try a different description.";
        if (provider == Provider.OpenAI)
        {
            if (root.GetProperty("status").GetString() != "completed") throw new InvalidDataException(incomplete);
            foreach (var item in root.GetProperty("output").EnumerateArray())
            {
                if (item.GetProperty("type").GetString() != "message") continue;
                foreach (var block in item.GetProperty("content").EnumerateArray())
                {
                    switch (block.GetProperty("type").GetString())
                    {
                        case "refusal": throw new InvalidDataException(refused);
                        case "output_text": return block.GetProperty("text").GetString() ?? "";
                    }
                }
            }
        }
        else
        {
            foreach (var choice in root.GetProperty("choices").EnumerateArray())
            {
                if (choice.GetProperty("finish_reason").GetString() != "stop") throw new InvalidDataException(incomplete);
                return choice.GetProperty("message").GetProperty("content").GetString() ?? "";
            }
        }
        throw new InvalidDataException("No scene was returned. Try generating again.");
    }

    // A 429 can require a billing change or just a short wait. Only map known
    // error codes to UI text, since the raw message may echo sensitive input.
    private static string OpenAILimit(byte[] content)
    {
        const string unknown = "Check API billing and the model's rate limits.";
        try
        {
            using var json = JsonDocument.Parse(content);
            if (json.RootElement.ValueKind != JsonValueKind.Object ||
                !json.RootElement.TryGetProperty("error", out var error) ||
                error.ValueKind != JsonValueKind.Object) return unknown;

            string? Field(string name) =>
                error.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString() : null;

            string? code = Field("code");
            string? type = Field("type");
            return code switch
            {
                "credit_balance_exhausted" => "API credits exhausted. Check the billing balance for this project.",
                "api_key_spend_limit_exceeded" => "This API key hit its monthly spending limit.",
                "project_spend_limit_exceeded" => "This project hit its monthly spending limit.",
                "organization_spend_limit_exceeded" => "Your organization hit its monthly spending limit.",
                "organization_usage_limit_exceeded" => "Your organization reached its approved API usage limit.",
                _ when code == "insufficient_quota" || type == "insufficient_quota" =>
                    "Insufficient API quota. Check your organization's credits and spending limits.",
                _ when code is "rate_limit_exceeded" or "slow_down" || type == "rate_limit_error" =>
                    "Rate limit reached. Wait before retrying or check the model's request and token limits.",
                _ => unknown
            };
        }
        catch (JsonException)
        {
            return unknown;
        }
    }

    internal sealed record Result(ScenePlan? Plan, string Message);

    public async Task<Result> GenerateAsync(Provider provider, string model, string key, string prompt,
        string baseUrl, bool structured, CancellationToken token)
    {
        try
        {
            using var request = provider == Provider.Local
                ? LocalRequest(baseUrl, model, prompt, structured)
                : OpenAIRequest(model, key, prompt);
            // Local models may need several minutes to load and generate a full scene.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMinutes(provider == Provider.Local ? 15 : 3));
            using var response = await client.SendAsync(request, deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                // Error bodies and exception messages can contain credentials or prompt text.
                string error = response.StatusCode switch
                {
                    _ when provider == Provider.Local => "Check the server URL and model ID. Try disabling structured output.",
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Check your API key and model access.",
                    HttpStatusCode.TooManyRequests =>
                        OpenAILimit(await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false)),
                    HttpStatusCode.BadRequest or HttpStatusCode.NotFound => "Check the model ID and structured output support.",
                    _ => "The request failed. Try again later."
                };
                return new(null, $"{provider} ({(int)response.StatusCode}). {error}");
            }
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false));
            string scene = ReadScene(provider, json.RootElement).Trim();
            // Some local models wrap unstructured replies in a Markdown code block.
            if (provider == Provider.Local && !structured && scene.EndsWith("```", StringComparison.Ordinal))
            {
                int line = scene.IndexOf('\n');
                if (line >= 0 && scene[..line].TrimEnd() is "```" or "```json") scene = scene[(line + 1)..^3];
            }
            var plan = ScenePlan.Parse(scene);
            return new(plan, $"Scene ready   ·   Bodies {plan.Bodies.Length}   ·   Joints {plan.Hinges.Length + plan.Distances.Length}");
        }
        catch (OperationCanceledException)
        {
            return new(null, token.IsCancellationRequested ? "Cancelled." : "Request timed out. Try a simpler scene.");
        }
        catch (HttpRequestException)
        {
            return new(null, provider == Provider.Local ? "Check that the local server is running at this URL." :
                $"Could not reach {provider}. Check your network connection.");
        }
        catch (InvalidDataException ex)
        {
            return new(null, ex.Message);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return new(null, "Invalid scene data. Try a simpler description.");
        }
    }
}
