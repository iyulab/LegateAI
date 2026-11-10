using System.Text.Json;
using LegateAI;

namespace LegateAI.Tests;

public class LineProtocolTests
{
    private static JsonElement Answer(string request) => JsonDocument.Parse(LineProtocol.Handle(request)).RootElement.Clone();

    private static string Example(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "spec", "examples", name)).ReplaceLineEndings(" ");

    [Fact]
    public void A_valid_record_is_ok()
    {
        var answer = Answer($$"""{"op":"validate","record":{{Example("valid/decision-alone.json")}}}""");
        Assert.True(answer.GetProperty("ok").GetBoolean());
        Assert.False(answer.TryGetProperty("errors", out _));
    }

    [Fact]
    public void An_invalid_record_lists_where_and_what()
    {
        var answer = Answer($$"""{"op":"validate","record":{{Example("invalid/decision-without-criteria.json")}}}""");
        Assert.False(answer.GetProperty("ok").GetBoolean());
        Assert.Contains(answer.GetProperty("errors").EnumerateArray(), e => e.GetProperty("path").GetString()!.Length >= 0 && e.GetProperty("message").GetString()!.Length > 0);
    }

    [Fact]
    public void A_log_is_checked_across_its_records()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "spec", "examples", "logs", "invalid", "decision-cites-unknown-criterion.jsonl"));
        var answer = Answer($$"""{"op":"check_log","records":[{{string.Join(',', lines)}}]}""");
        Assert.False(answer.GetProperty("ok").GetBoolean());
        var error = answer.GetProperty("errors").EnumerateArray().Single();
        Assert.Equal("1", error.GetProperty("rule").GetString());
        Assert.Equal("d-2", error.GetProperty("id").GetString());
    }

    [Fact]
    public void The_floor_answers_with_its_reasons()
    {
        var answer = Answer("""{"op":"floor","floor":{"way_back_named":false,"inside_commission":true,"visible_outside":true}}""");
        Assert.False(answer.GetProperty("permits_alone").GetBoolean());
        Assert.Equal(["no_way_back", "visible_outside"], answer.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()).ToArray());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"op":"dance"}""")]
    [InlineData("""{"op":"validate"}""")]
    [InlineData("""{"op":"floor","floor":{"way_back_named":"yes","inside_commission":true,"visible_outside":true}}""")]
    [InlineData("""{"op":"check_log","records":{}}""")]
    public void A_line_that_is_not_a_request_is_answered_and_not_fatal(string line)
    {
        var answer = Answer(line);
        Assert.False(answer.GetProperty("ok").GetBoolean());
        Assert.True(answer.GetProperty("error").GetString()!.Length > 0);
    }

    [Fact]
    public void A_response_is_one_line()
    {
        Assert.DoesNotContain('\n', LineProtocol.Handle("""{"op":"floor","floor":{"way_back_named":true,"inside_commission":true,"visible_outside":false}}"""));
    }

    [Fact]
    public void A_placement_is_answered_with_the_weight_and_what_a_decision_records_of_it()
    {
        var history = string.Join(",", new[] { Example("valid/criterion-stated.json"), Example("valid/decision-alone.json") });
        var answer = Answer($$"""{"op":"place","kind":"files.rewrite-own-draft","floor":{"way_back_named":true,"inside_commission":true,"visible_outside":false},"history":[{{history}}]}""");
        Assert.Equal("provisional", answer.GetProperty("weight").GetString());
        Assert.Equal("not_earned", answer.GetProperty("placement").GetProperty("reasons")[0].GetString());
        Assert.Equal(20, answer.GetProperty("placement").GetProperty("evidence").GetProperty("min_samples").GetInt32());
    }

    [Fact]
    public void A_placement_with_the_floor_failing_asks_and_a_bad_request_is_refused()
    {
        var asked = Answer("""{"op":"place","kind":"k","floor":{"way_back_named":false,"inside_commission":true,"visible_outside":false}}""");
        Assert.Equal("ask", asked.GetProperty("weight").GetString());
        Assert.Equal("no_way_back", asked.GetProperty("placement").GetProperty("reasons")[0].GetString());
        Assert.False(asked.GetProperty("placement").TryGetProperty("evidence", out _));

        Assert.False(Answer("""{"op":"place","kind":"k"}""").GetProperty("ok").GetBoolean());
        Assert.False(Answer("""{"op":"place","kind":"k","floor":{"way_back_named":true,"inside_commission":true,"visible_outside":false},"policy":{"min_samples":20,"window":5}}""").GetProperty("ok").GetBoolean());
    }
}
