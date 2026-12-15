using System.Text.Json;
using RengaIdsChecker.Core.Model;

namespace RengaIdsChecker.Core.Tests;

/// <summary>Загрузка JSON-фикстуры (tools/ifc_to_fixture.py) в CheckModel с фактическими типами IFC.</summary>
public static class FixtureLoader
{
    public static CheckModel Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = doc.RootElement;
        var model = new CheckModel { SchemaVersion = root.GetProperty("schema").GetString() ?? "IFC4", IsPrediction = false, Description = Path.GetFileName(path) };
        foreach (var o in root.GetProperty("objects").EnumerateArray())
        {
            var obj = new CheckObject
            {
                Id = o.GetProperty("id").GetInt32(),
                Key = o.GetProperty("key").GetString() ?? string.Empty,
                Name = o.GetProperty("name").GetString() ?? string.Empty,
                NativeType = o.GetProperty("class").GetString() ?? string.Empty,
                GroupKey = o.GetProperty("class").GetString() ?? string.Empty,
                GroupDisplay = o.GetProperty("class").GetString() ?? string.Empty,
                IfcClass = o.GetProperty("class").GetString(),
                PredefinedType = o.GetProperty("predefined").ValueKind == JsonValueKind.String ? o.GetProperty("predefined").GetString() : null,
                PredefinedTypeRaw = o.TryGetProperty("predefinedRaw", out var raw) && raw.ValueKind == JsonValueKind.String ? raw.GetString() : null,
                ClassOrigin = ClassOrigin.Actual,
                AttributesComplete = true,
            };

            foreach (var a in o.GetProperty("attributes").EnumerateObject())
            {
                var v = ReadValue(a.Value);
                obj.Attributes[a.Name] = new AttributeData { Name = a.Name, State = v is null || v.Value.IsEmpty ? DataState.Empty : DataState.Value, Value = v };
            }

            foreach (var ps in o.GetProperty("psets").EnumerateArray())
            {
                var set = new PropertySetData { Name = ps.GetProperty("name").GetString() ?? string.Empty, IsQuantitySet = ps.GetProperty("qto").GetBoolean() };
                foreach (var p in ps.GetProperty("props").EnumerateArray())
                {
                    var pd = new PropertyData
                    {
                        Name = p.GetProperty("name").GetString() ?? string.Empty,
                        IfcType = p.GetProperty("ifcType").ValueKind == JsonValueKind.String ? p.GetProperty("ifcType").GetString() : null,
                        TypeOrigin = TypeOrigin.Actual,
                        FromType = p.GetProperty("fromType").GetBoolean(),
                        State = p.GetProperty("state").GetString() switch
                        {
                            "Value" => DataState.Value,
                            "NotReadable" => DataState.Empty, // complex / reference — по IDS «нет значения»
                            _ => DataState.Empty,
                        },
                    };
                    foreach (var v in p.GetProperty("values").EnumerateArray())
                    {
                        var val = ReadValue(v);
                        if (val is not null)
                        {
                            pd.Values.Add(val.Value);
                        }
                    }

                    if (p.TryGetProperty("valueTypes", out var vt) && vt.ValueKind == JsonValueKind.Array)
                    {
                        pd.ValueTypes = vt.EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToList();
                    }

                    set.Properties.Add(pd);
                }

                obj.PropertySets.Add(set);
            }

            model.Objects.Add(obj);
        }

        return model;
    }

    private static IfcValue? ReadValue(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var kind = e.GetProperty("kind").GetString();
        var hasValue = e.TryGetProperty("value", out var v);
        return kind switch
        {
            "String" => IfcValue.FromString(v.GetString() ?? string.Empty),
            "Integer" => IfcValue.FromInteger(v.GetInt64()),
            "Real" => IfcValue.FromReal(v.GetDouble()),
            "Boolean" => IfcValue.FromBool(v.GetBoolean()),
            "Logical" => IfcValue.FromLogical(hasValue && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null),
            "Reference" => new IfcValue(ValueKind.Reference),
            _ => null,
        };
    }
}
