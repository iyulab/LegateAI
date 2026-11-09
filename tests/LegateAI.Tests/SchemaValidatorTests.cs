using System.Text.Json;
using LegateAI;

namespace LegateAI.Tests;

/// <summary>The engine's own edges — what the conformance data cannot say about it.</summary>
public class SchemaValidatorTests
{
    private const string Id = "https://example.test/s.schema.json";

    private static IReadOnlyList<SchemaError> Check(string schemaBody, string instance)
    {
        var validator = SchemaValidator.FromDocuments([$$"""{"$id":"{{Id}}",{{schemaBody}}}"""]);
        using var document = JsonDocument.Parse(instance);
        return validator.Validate(document.RootElement, new Uri(Id));
    }

    [Fact]
    public void A_keyword_the_engine_does_not_implement_is_refused_not_ignored()
    {
        Assert.Throws<NotSupportedException>(() => Check("\"oneOf\":[{\"type\":\"string\"}]", "\"x\""));
    }

    [Fact]
    public void A_pattern_ending_in_a_dollar_means_the_end_of_the_text_not_before_a_final_newline()
    {
        const string schema = "\"type\":\"string\",\"pattern\":\"^[a-z]+$\"";
        Assert.Empty(Check(schema, "\"abc\""));
        Assert.NotEmpty(Check(schema, "\"abc\\n\""));
    }

    [Fact]
    public void A_length_counts_characters_not_utf16_units()
    {
        const string schema = "\"type\":\"string\",\"maxLength\":2";
        Assert.Empty(Check(schema, "\"😀😀\""));
        Assert.NotEmpty(Check(schema, "\"😀😀😀\""));
    }

    [Theory]
    [InlineData("2026-11-08T09:30:00Z", true)]
    [InlineData("2026-11-08T09:30:00.25+09:00", true)]
    [InlineData("2026-11-08 09:30:00Z", false)]
    [InlineData("2026-11-08T09:30:00", false)]
    [InlineData("2026-13-08T09:30:00Z", false)]
    [InlineData("yesterday", false)]
    public void A_date_time_is_rfc_3339(string text, bool valid)
    {
        Assert.Equal(valid, Check("\"format\":\"date-time\"", JsonSerializer.Serialize(text)).Count == 0);
    }

    [Fact]
    public void An_undeclared_field_is_named_where_it_is()
    {
        var errors = Check("\"type\":\"object\",\"properties\":{\"a\":{\"type\":\"string\"}},\"additionalProperties\":false", "{\"a\":\"x\",\"b/c\":1}");
        var error = Assert.Single(errors);
        Assert.Equal("/b~1c", error.Path);
    }

    [Fact]
    public void An_if_without_its_fields_applies_its_then_as_json_schema_says()
    {
        // «if» on a property that is absent holds vacuously — which is why the specification's schemas guard with «required» where they mean to.
        const string schema = "\"if\":{\"properties\":{\"w\":{\"const\":1}}},\"then\":{\"required\":[\"x\"]}";
        Assert.NotEmpty(Check(schema, "{}"));
        Assert.Empty(Check(schema, "{\"w\":2}"));
        Assert.Empty(Check(schema, "{\"w\":1,\"x\":0}"));
    }

    [Fact]
    public void An_integer_is_a_number_without_a_fraction()
    {
        Assert.Empty(Check("\"type\":\"integer\"", "2"));
        Assert.Empty(Check("\"type\":\"integer\"", "2.0"));
        Assert.NotEmpty(Check("\"type\":\"integer\"", "2.5"));
    }

    [Fact]
    public void The_embedded_schemas_are_the_specifications_files_byte_for_byte()
    {
        var assembly = typeof(SchemaValidator).Assembly;
        foreach (var name in new[] { "common", "criterion", "question", "counsel", "decision", "recheck" })
        {
            using var embedded = assembly.GetManifestResourceStream($"spec/{name}.schema.json") ?? throw new InvalidOperationException($"{name} is not embedded");
            using var reader = new StreamReader(embedded);
            Assert.Equal(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "spec", "schemas", $"{name}.schema.json")), reader.ReadToEnd());
        }
    }
}
