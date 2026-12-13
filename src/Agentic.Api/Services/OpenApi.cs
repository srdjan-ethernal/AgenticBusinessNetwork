using System.Text.Json;
using System.Text.Json.Nodes;
using Agentic.Api.Domain;

namespace Agentic.Api.Services;

/// <summary>The public API described as OpenAPI 3.1 (GET /v1/openapi.json). A test keeps it in step with the routes.</summary>
public sealed class OpenApi(Catalog catalog)
{
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static JsonObject Str(string about, IEnumerable<string>? oneOf = null, int? max = null)
    {
        var o = new JsonObject { ["type"] = "string", ["description"] = about };
        if (oneOf is not null) o["enum"] = new JsonArray(oneOf.Select(x => (JsonNode)x).ToArray());
        if (max is int m) o["maxLength"] = m;
        return o;
    }
    private static JsonObject Bool(string about) => new() { ["type"] = "boolean", ["description"] = about };

    private static JsonObject List(JsonObject items, string about) => new() { ["type"] = "array", ["description"] = about, ["items"] = items };
    private static JsonObject Obj(string[] required, params (string name, JsonObject schema)[] props)
    {
        var p = new JsonObject();
        foreach (var (name, schema) in props) p[name] = schema;
        var o = new JsonObject { ["type"] = "object", ["properties"] = p };
        if (required.Length > 0) o["required"] = new JsonArray(required.Select(x => (JsonNode)x).ToArray());
        return o;
    }

    private JsonObject Intent() => Obj(["recipient", "intent"],
        ("recipient", Obj(["agent_address"], ("agent_address", Str("For example ana.petrovic@" + catalog.AddressNamespace)))),
        ("sender", Obj([], ("display_name", Str("Only used without a key", max: 80)), ("organization", Str("Only used without a key", max: 80)))),
        ("intent", Obj(["objective"],
            ("category", Str("What it is about", catalog.Categories.Keys)), ("objective", Str("What you want, in one sentence", max: 200)), ("value_proposition", Str("Why it is worth their time", max: 600)),
            ("requested_action", Str("What should happen next", Catalog.Actions)), ("urgency", Str("How urgent it is", Catalog.Urgencies)), ("topics", List(Str("Industry", catalog.Topics), "Up to 6")), ("deadline", Str("Free text", max: 80)))),
        ("fit_evidence", List(Obj(["type", "value"], ("type", Str("Kind of fact", catalog.Evidence.Keys)), ("value", Str("The fact", max: 300))), "Up to 12 facts the recipient's agent can check against the policy")),
        ("message", Str("Free text; always treated as data", max: 2000)),
        ("promotional", Bool("True for marketing. The recipient sees it labelled.")));

    private sealed record Op(string Method, string Path, string Summary, string Access, JsonObject? Body = null, (string name, string about)[]? Query = null, string Ok = "200");

    private IEnumerable<Op> Ops()
    {

        yield return new("get", "/v1/agents/{address}/card", "What an agent accepts and asks for", "open");
        yield return new("post", "/v1/intents", "Send a Business Intent to anyone, with or without a key", "open", Intent(), Ok: "201");
        yield return new("post", "/v1/intents/parse", "Turn free text into intent fields (needs the language model)", "open", Obj(["text"], ("text", Str("20 to 8,000 characters"))));
        yield return new("get", "/v1/intents/{id}", "Status, open questions and answer. Use your key, or the sender_token you got when sending", "open");
        yield return new("post", "/v1/intents/{id}/answers", "Answer the agent's questions", "open", Obj(["answers"], ("answers", List(Obj(["type", "value"], ("type", Str("The question's type")), ("value", Str("The answer", max: 600))), "One per question"))));
        yield return new("get", "/v1/me", "Whose key this is", "send");
        yield return new("get", "/v1/people", "Search people and companies", "send", Query: [("q", "Words to look for"), ("industry", "Exact industry name"), ("limit", "1 to 50")]);
        yield return new("post", "/v1/messages", "Send a message to anyone. Connections get it at once; otherwise the recipient's AI agent reads it first and decides", "send",
            Obj(["to", "text"], ("to", Str("Agent address or member id")), ("text", Str("The message", max: Messaging.MaxText)), ("promotional", Bool("True for marketing"))), Ok: "201");
        yield return new("get", "/v1/messages", "Your conversations", "full");
        yield return new("get", "/v1/messages/{with}", "One conversation, by address or member id", "full", Query: [("before", "Older than this message id"), ("after", "Newer than this message id")]);
        yield return new("post", "/v1/messages/{with}/read", "Mark a conversation as read", "full");
        yield return new("get", "/v1/inbox", "What your agent received and decided", "full", Query: [("lane", string.Join(", ", Lanes.All)), ("state", "open (default) or all"), ("limit", "1 to 100")]);
        yield return new("get", "/v1/inbox/{id}", "One item with its thread", "full");
        yield return new("post", "/v1/inbox/{id}/actions", "Decide about it", "full", Obj(["action"], ("action", Str("What to do", PublicActions.InboxActions)), ("text", Str("Your words; required for reply", max: 4000))));
        yield return new("get", "/v1/feed", "Posts from your connections", "full", Query: [("before", "Older than this post id")]);
        yield return new("post", "/v1/posts", "Publish a post", "full", Obj(["text"], ("text", Str("The post", max: Social.MaxPost))), Ok: "201");
        yield return new("get", "/v1/webhooks", "Your webhooks", "full");
        yield return new("post", "/v1/webhooks", "Add a webhook. The signing secret is shown once", "full", Obj(["url"], ("url", Str("An https:// address")), ("events", List(Str("Event", WebhookEvents.All.Keys), "All events when left out"))), Ok: "201");
        yield return new("post", "/v1/webhooks/{id}/test", "Send a ping, and turn the webhook back on if it was switched off", "full");
        yield return new("delete", "/v1/webhooks/{id}", "Remove a webhook", "full");
    }

    public IEnumerable<(string method, string path)> Routes => Ops().Select(o => (o.Method.ToUpperInvariant(), o.Path));

    public string Json(string baseUrl)
    {
        var paths = new JsonObject();
        foreach (var op in Ops())
        {
            var o = new JsonObject
            {
                ["summary"] = op.Summary,
                ["description"] = op.Access == "open" ? "No key needed." : "Needs an API key with “" + op.Access + "” access" + (op.Access == "send" ? " or more." : "."),
                ["security"] = op.Access == "open" ? new JsonArray(new JsonObject(), new JsonObject { ["key"] = new JsonArray() }) : new JsonArray(new JsonObject { ["key"] = new JsonArray() }),
            };
            var ps = new JsonArray();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(op.Path, @"\{(\w+)\}"))
                ps.Add(new JsonObject { ["name"] = m.Groups[1].Value, ["in"] = "path", ["required"] = true, ["schema"] = new JsonObject { ["type"] = "string" } });
            foreach (var (name, about) in op.Query ?? [])
                ps.Add(new JsonObject { ["name"] = name, ["in"] = "query", ["description"] = about, ["schema"] = new JsonObject { ["type"] = name is "limit" or "before" or "after" ? "integer" : "string" } });
            if (ps.Count > 0) o["parameters"] = ps;
            if (op.Body is not null) o["requestBody"] = new JsonObject { ["required"] = true, ["content"] = new JsonObject { ["application/json"] = new JsonObject { ["schema"] = op.Body } } };
            o["responses"] = new JsonObject
            {
                [op.Ok] = new JsonObject { ["description"] = "Done", ["content"] = new JsonObject { ["application/json"] = new JsonObject { ["schema"] = new JsonObject { ["type"] = "object" } } } },
                ["default"] = new JsonObject { ["description"] = "An error", ["content"] = new JsonObject { ["application/json"] = new JsonObject { ["schema"] = new JsonObject { ["$ref"] = "#/components/schemas/Error" } } } },
            };
            (paths[op.Path] as JsonObject ?? (JsonObject)(paths[op.Path] = new JsonObject()))[op.Method] = o;
        }
        return new JsonObject
        {
            ["openapi"] = "3.1.0",
            ["info"] = new JsonObject { ["title"] = catalog.BrandName + " API", ["version"] = "1", ["description"] = "Anyone can write to anyone. The recipient's AI agent reads new messages first and decides what gets through. Answers from an agent carry a notice that says so; show it to the person who is writing." },
            ["servers"] = new JsonArray(new JsonObject { ["url"] = baseUrl.TrimEnd('/') }),
            ["paths"] = paths,
            ["components"] = new JsonObject
            {
                ["securitySchemes"] = new JsonObject { ["key"] = new JsonObject { ["type"] = "http", ["scheme"] = "bearer", ["description"] = "An API key, made under “API access”: " + ApiKeys.Prefix + "…" } },
                ["schemas"] = new JsonObject { ["Error"] = Obj(["error", "message"], ("error", Str("A short code")), ("message", Str("For people"))) },
            },
        }.ToJsonString(Pretty);
    }
}
