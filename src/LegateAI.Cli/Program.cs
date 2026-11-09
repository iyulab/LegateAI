using System.Text;
using LegateAI;

// legate — the reference implementation of the LegateAI records, as a process.
//
//   legate                 reads one JSON request per line on standard input and answers one JSON line each (see LineProtocol)
//   legate check [file]    checks a log (one JSON record per line; standard input when no file) and prints what is wrong, one JSON line each;
//                          the exit code is 0 when the log conforms, 1 when it does not, 2 when it could not be read

Console.InputEncoding = new UTF8Encoding(false);
Console.OutputEncoding = new UTF8Encoding(false);

if (args.Length > 0 && args[0] == "check")
{
    return Check(args.Length > 1 ? args[1] : null);
}

if (args.Length > 0)
{
    await Console.Error.WriteLineAsync("usage: legate | legate check [file]");
    return 2;
}

string? line;
while ((line = await Console.In.ReadLineAsync()) is not null)
{
    if (line.Length > 0)
    {
        await Console.Out.WriteLineAsync(LineProtocol.Handle(line));
        await Console.Out.FlushAsync();
    }
}

return 0;

static int Check(string? file)
{
    var records = new List<System.Text.Json.JsonElement>();
    using var reader = file is null ? Console.In : new StreamReader(file, new UTF8Encoding(false));
    string? line;
    var number = 0;
    while ((line = reader.ReadLine()) is not null)
    {
        number++;
        if (line.Length == 0)
        {
            continue;
        }

        try
        {
            records.Add(System.Text.Json.JsonDocument.Parse(line).RootElement.Clone());
        }
        catch (System.Text.Json.JsonException exception)
        {
            Console.Error.WriteLine($"line {number}: not JSON: {exception.Message}");
            return 2;
        }
    }

    var errors = RecordLog.Check(records);
    foreach (var error in errors)
    {
        Console.Out.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { index = error.Index, id = error.Id, rule = error.Rule, path = error.Path, message = error.Message }, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }));
    }

    return errors.Count == 0 ? 0 : 1;
}
