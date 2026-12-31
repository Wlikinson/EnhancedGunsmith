using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using EnhancedGunsmith;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;

// Exercise the real SPT serializer in an isolated process, without starting the server.
internal static class ServerCheck
{
    internal static void Run(string runtime, JsonElement items, int expected)
    {
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = System.IO.Path.Combine(runtime, name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
        RoundTrip(items, expected);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RoundTrip(JsonElement items, int expected)
    {
        var json = new JsonUtil(new IJsonConverterRegistrator[] { new SptJsonConverterRegistrator() });
        int passed = 0;

        foreach (var item in items.EnumerateObject())
        {
            var raw = item.Value.GetProperty("_props");
            if (item.Value.GetProperty("_type").GetString() != "Item" || !raw.TryGetProperty("RecolDispersion", out _))
            {
                continue;
            }

            var model = json.Deserialize<TemplateItem>(item.Value.GetRawText());
            var p = model.Properties;
            double?[] fields =
            {
                p.RecolDispersion,
                p.RecoilCategoryMultiplierHandRotation,
                p.RecoilDampingHandRotation,
                p.RecoilReturnSpeedHandRotation,
                p.RecoilReturnPathDampingHandRotation,
                p.RecoilCamera
            };

            using var encoded = JsonDocument.Parse(json.Serialize<TemplateItem>(model, false));
            var result = encoded.RootElement.GetProperty("_props");
            for (int i = 0; i < Rules.RecoilStatCount; i++)
            {
                var stat = Rules.Stats[i];
                double input = raw.GetProperty(stat.ToString()).GetDouble();
                if (fields[i] != input || result.GetProperty(stat.ToString()).GetDouble() != input)
                {
                    throw new InvalidDataException($"SPT round-trip: {item.Name} / {stat}");
                }
            }

            const string stable = nameof(Stat.RecoilStableIndexShot);
            if (result.GetProperty(stable).GetInt32() != raw.GetProperty(stable).GetInt32())
            {
                throw new InvalidDataException($"SPT round-trip: {item.Name} / {stable}");
            }
            passed++;
        }

        if (passed != expected)
        {
            throw new InvalidDataException("SPT item count mismatch");
        }

        const string probe = "{\"RecolDispersion\":9.5,\"EG_Probe\":{\"factor\":0.9}}";
        var test = json.Deserialize<TemplateItemProperties>(probe);
        using var output = JsonDocument.Parse(json.Serialize<TemplateItemProperties>(test, false));
        if (test.RecolDispersion != 9.5
            || output.RootElement.GetProperty("RecolDispersion").GetDouble() != 9.5
            || output.RootElement.GetProperty("EG_Probe").GetProperty("factor").GetDouble() != 0.9)
        {
            throw new InvalidDataException("SPT extension property or numeric precision lost");
        }

        Console.WriteLine(
            $"PASS: SPT JsonUtil + SptJsonConverterRegistrator: {passed} templates x 7 fields; fractional and extension probes (server only)");
    }
}
