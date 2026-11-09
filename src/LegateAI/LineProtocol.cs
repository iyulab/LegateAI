using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LegateAI;

/// <summary>
/// The process-boundary form of the reference implementation: one JSON request per line in, one JSON response per line out.
/// The <c>legate</c> command is this and nothing else, so an agent in any language uses the library by starting the command.
/// </summary>
/// <remarks>
/// <code>
/// {"op":"validate","record":{…}}                          → {"ok":true} | {"ok":false,"errors":[{"path":"/id","message":"…"}]}
/// {"op":"check_log","records":[{…},{…}]}                  → {"ok":true} | {"ok":false,"errors":[{"index":1,"id":"d-1","rule":"1","path":"/criteria","message":"…"}]}
/// {"op":"floor","floor":{"way_back_named":true,"inside_commission":true,"visible_outside":false}}
///                                                         → {"permits_alone":true,"reasons":[]}
/// {"op":"draw","decision":{…},"history":[{…recheck…}],"key":"hex digits","at":"2026-11-09T09:30:00Z","recheck_id":"r-1","policy":{"base":0.2,"floor":0.02,"ceiling":1,"window":5}}
///                                                         → {"drawn":false,"probability":0.2,"method":"…"} | {"drawn":true,"probability":0.2,"method":"…","recheck":{…}}
/// </code>
/// A line that is not a request gets <c>{"ok":false,"error":"…"}</c> and the next line is read; the protocol never ends on one bad line.
/// </remarks>
public static class LineProtocol
{
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Answers one request line with one response line (without the line break).</summary>
    public static string Handle(string line)
    {
        try
        {
            using var request = JsonDocument.Parse(line);
            var root = request.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("op", out var op) || op.ValueKind != JsonValueKind.String)
            {
                return Failure("a request is a JSON object with an «op»");
            }

            return op.GetString() switch
            {
                "validate" => root.TryGetProperty("record", out var record) ? Validate(record) : Failure("«validate» needs a «record»"),
                "check_log" => root.TryGetProperty("records", out var records) && records.ValueKind == JsonValueKind.Array ? CheckLog(records) : Failure("«check_log» needs «records», an array"),
                "floor" => root.TryGetProperty("floor", out var floor) ? Judge(floor) : Failure("«floor» needs a «floor»"),
                "draw" => Draw(root),
                var other => Failure($"«{other}» is not an op; use validate, check_log, floor or draw"),
            };
        }
        catch (JsonException exception)
        {
            return Failure($"not JSON: {exception.Message}");
        }
    }

    private static string Validate(JsonElement record)
    {
        var errors = RecordLog.ValidateRecord(record);
        return Write(writer =>
        {
            writer.WriteBoolean("ok", errors.Count == 0);
            if (errors.Count > 0)
            {
                writer.WriteStartArray("errors");
                foreach (var error in errors)
                {
                    writer.WriteStartObject();
                    writer.WriteString("path", error.Path);
                    writer.WriteString("message", error.Message);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }
        });
    }

    private static string CheckLog(JsonElement records)
    {
        var errors = RecordLog.Check(records.EnumerateArray().ToList());
        return Write(writer =>
        {
            writer.WriteBoolean("ok", errors.Count == 0);
            if (errors.Count > 0)
            {
                writer.WriteStartArray("errors");
                foreach (var error in errors)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("index", error.Index);
                    if (error.Id is not null)
                    {
                        writer.WriteString("id", error.Id);
                    }

                    writer.WriteString("rule", error.Rule);
                    writer.WriteString("path", error.Path);
                    writer.WriteString("message", error.Message);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }
        });
    }

    private static string Judge(JsonElement floor)
    {
        if (floor.ValueKind != JsonValueKind.Object
            || !Flag(floor, "way_back_named", out var wayBack)
            || !Flag(floor, "inside_commission", out var inside)
            || !Flag(floor, "visible_outside", out var visible))
        {
            return Failure("a «floor» is an object with the booleans way_back_named, inside_commission and visible_outside");
        }

        var verdict = Floor.Judge(new FloorReading(wayBack, inside, visible));
        return Write(writer =>
        {
            writer.WriteBoolean("permits_alone", verdict.PermitsAlone);
            writer.WriteStartArray("reasons");
            foreach (var reason in verdict.Reasons)
            {
                writer.WriteStringValue(reason);
            }

            writer.WriteEndArray();
        });
    }

    private static string Draw(JsonElement request)
    {
        if (!request.TryGetProperty("decision", out var decision)
            || !request.TryGetProperty("key", out var keyText) || keyText.ValueKind != JsonValueKind.String
            || !request.TryGetProperty("at", out var at) || at.ValueKind != JsonValueKind.String
            || !request.TryGetProperty("recheck_id", out var recheckId) || recheckId.ValueKind != JsonValueKind.String)
        {
            return Failure("«draw» needs a «decision», a hex «key», the time «at» and a «recheck_id»");
        }

        byte[] key;
        try
        {
            key = Convert.FromHexString(keyText.GetString()!);
        }
        catch (FormatException)
        {
            return Failure("the «key» is hexadecimal text");
        }

        var history = request.TryGetProperty("history", out var records) && records.ValueKind == JsonValueKind.Array ? records.EnumerateArray().ToList() : [];
        var policy = new DrawPolicy();
        if (request.TryGetProperty("policy", out var given) && given.ValueKind == JsonValueKind.Object)
        {
            policy = new DrawPolicy(
                given.TryGetProperty("base", out var b) && b.TryGetDouble(out var bd) ? bd : policy.Base,
                given.TryGetProperty("floor", out var f) && f.TryGetDouble(out var fd) ? fd : policy.Floor,
                given.TryGetProperty("ceiling", out var c) && c.TryGetDouble(out var cd) ? cd : policy.Ceiling,
                given.TryGetProperty("window", out var w) && w.TryGetInt32(out var wi) ? wi : policy.Window);
        }

        DrawOutcome outcome;
        try
        {
            outcome = RecheckDraw.Draw(decision, history, key, at.GetString()!, recheckId.GetString()!, policy);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return Failure(exception.Message);
        }

        return Write(writer =>
        {
            writer.WriteBoolean("drawn", outcome.Drawn);
            writer.WriteNumber("probability", outcome.Probability);
            writer.WriteString("method", outcome.Method);
            if (outcome.Recheck is not null)
            {
                writer.WritePropertyName("recheck");
                outcome.Recheck.WriteTo(writer);
            }
        });
    }

    private static bool Flag(JsonElement owner, string name, out bool value)
    {
        value = false;
        if (!owner.TryGetProperty(name, out var member) || member.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return false;
        }

        value = member.GetBoolean();
        return true;
    }

    private static string Failure(string message) => Write(writer =>
    {
        writer.WriteBoolean("ok", false);
        writer.WriteString("error", message);
    });

    private static string Write(Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
