using RengaIdsChecker.Core.Engine;
using RengaIdsChecker.Core.Ids;

namespace RengaIdsChecker.Core.Tests;

/// <summary>
/// Прогон официального набора buildingSMART (пары .ids + фикстура из .ifc).
/// Ожидаемый исход — по префиксу имени: pass / fail / invalid (invalid = хотя бы одно требование не выполнено или IDS недопустим).
/// Пары с фасетами, которые ядро не поддерживает (classification, material, partOf), учитываются отдельно — «вне области».
/// </summary>
public static class Conformance
{
    public sealed record CaseResult(string Folder, string Name, string Expected, string Actual, bool InScope, bool Ok, string Detail);

    public static List<CaseResult> Run(string idsRoot, string fixtureRoot)
    {
        var results = new List<CaseResult>();
        foreach (var idsPath in Directory.GetFiles(idsRoot, "*.ids", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            var rel = Path.GetRelativePath(idsRoot, idsPath);
            var folder = Path.GetDirectoryName(rel) ?? string.Empty;
            var name = Path.GetFileNameWithoutExtension(idsPath);
            var expected = name.StartsWith("pass", StringComparison.Ordinal) ? "pass" : name.StartsWith("fail", StringComparison.Ordinal) ? "fail" : "invalid";
            var fixture = Path.Combine(fixtureRoot, Path.ChangeExtension(rel, ".json"));

            var ids = IdsReader.Load(idsPath);
            var inScope = ids.Document is null || ids.Document.Specifications.All(s =>
                s.Applicability.Concat(s.Requirements).All(f => f.Kind is FacetKind.Entity or FacetKind.Property or FacetKind.Attribute));

            string actual;
            string detail = string.Empty;
            if (!ids.CanRun)
            {
                actual = "invalid";
                detail = string.Join(" | ", ids.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Message)).Replace('\n', ' ');
            }
            else if (!File.Exists(fixture))
            {
                actual = "no-fixture";
            }
            else
            {
                var model = FixtureLoader.Load(fixture);
                var run = new IdsEngine().Run(ids, model);
                var bad = run.Specifications.Where(s => s.Status is not (SpecStatus.Pass or SpecStatus.NotApplicable)).ToList();
                actual = bad.Count == 0 ? "pass" : bad.Any(s => s.Status is SpecStatus.Fail or SpecStatus.InvalidIds) ? "fail" : "incomplete";
                detail = string.Join(" | ", bad.Select(s => s.Status + ": " + string.Join("; ",
                    s.Objects.SelectMany(o => o.Checks).Where(c => c.Status != CheckStatus.Pass).Select(c => c.Message).Take(2))
                    + string.Join("; ", s.Notes.Take(1))));
            }

            var ok = expected == actual || (expected == "invalid" && actual is "fail" or "invalid");
            results.Add(new CaseResult(folder, name, expected, actual, inScope, ok, detail));
        }

        return results;
    }

    public static int Report(List<CaseResult> results, string title, bool verbose)
    {
        var inScope = results.Where(r => r.InScope).ToList();
        Console.WriteLine($"== {title}: всего пар {results.Count}, в области ядра {inScope.Count}, совпало {inScope.Count(r => r.Ok)}, расхождений {inScope.Count(r => !r.Ok)}");
        foreach (var g in inScope.GroupBy(r => r.Folder).OrderBy(g => g.Key))
        {
            Console.WriteLine($"   {g.Key,-15} {g.Count(r => r.Ok),3} / {g.Count(),3}");
        }

        if (verbose)
        {
            foreach (var r in inScope.Where(r => !r.Ok))
            {
                Console.WriteLine($"   MISMATCH {r.Folder}/{r.Name}: ожидалось {r.Expected}, получено {r.Actual}. {r.Detail}");
            }
        }

        return inScope.Count(r => !r.Ok);
    }
}
