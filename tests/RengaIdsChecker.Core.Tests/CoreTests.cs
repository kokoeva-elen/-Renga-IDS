using System.Text;
using RengaIdsChecker.Core.Engine;
using RengaIdsChecker.Core.Ids;
using RengaIdsChecker.Core.Matching;
using RengaIdsChecker.Core.Model;

namespace RengaIdsChecker.Core.Tests;

public static class Paths
{
    public static string Fixture(params string[] parts) => Path.Combine(new[] { AppContext.BaseDirectory, "fixtures" }.Concat(parts).ToArray());
}

public static class PatternTests
{
    [Test]
    public static void ImplicitAnchors() => Assert.False(XsdPattern.IsFullMatch("REI", "REI 60"));

    [Test]
    public static void SimpleClassAndQuantifier() => Assert.True(XsdPattern.IsFullMatch(@"W\d{1,2}", "W12"));

    [Test]
    public static void CaretAndDollarAreLiterals() => Assert.True(XsdPattern.IsFullMatch("a^b$", "a^b$"));

    [Test]
    public static void DotDoesNotMatchNewline() => Assert.False(XsdPattern.IsFullMatch("a.b", "a\nb"));

    [Test]
    public static void ClassSubtraction() => Assert.False(XsdPattern.IsFullMatch("[a-z-[aeiou]]+", "abc"));

    [Test]
    public static void NonCapturingGroupIsNormalizedWithNote()
    {
        var t = XsdPattern.Translate("(?:Г1|Г2|НГ)");
        Assert.NotNull(t.Regex);
        Assert.True(t.CompatibilityNote is not null);
        Assert.True(t.Regex!.IsMatch("НГ"));
    }

    [Test]
    public static void LookaheadRejected() => Assert.True(XsdPattern.Translate("(?=a)a").Regex is null);

    [Test]
    public static void ReferenceExampleFromAgr() => Assert.True(XsdPattern.IsFullMatch(@"(?:R|E|RE|REI|EI)\s\d{2,3}", "REI 60"));
}

public static class MatcherTests
{
    [Test]
    public static void StringsAreCaseSensitive() => Assert.False(ValueMatcher.Matches(IdsValue.Simple("Стена"), IfcValue.FromString("стена")));

    [Test]
    public static void IgnoreCaseOption() => Assert.True(ValueMatcher.Matches(IdsValue.Simple("Стена"), IfcValue.FromString("стена"), ignoreCase: true));

    [Test]
    public static void RealTolerance()
    {
        Assert.True(ValueMatcher.Matches(IdsValue.Simple("0.4"), IfcValue.FromReal(0.4000003)));
        Assert.False(ValueMatcher.Matches(IdsValue.Simple("0.4"), IfcValue.FromReal(0.40001)));
    }

    [Test]
    public static void IntegerNeedsIntegerLiteral()
    {
        Assert.True(ValueMatcher.Matches(IdsValue.Simple("42"), IfcValue.FromInteger(42)));
        Assert.False(ValueMatcher.Matches(IdsValue.Simple("42.0"), IfcValue.FromInteger(42)));
    }

    [Test]
    public static void BooleansLowercase()
    {
        Assert.True(ValueMatcher.Matches(IdsValue.Simple("true"), IfcValue.FromBool(true)));
        Assert.False(ValueMatcher.Matches(IdsValue.Simple("TRUE"), IfcValue.FromBool(true)));
    }

    [Test]
    public static void EmptyStringNeverMatches() => Assert.False(ValueMatcher.Matches(new IdsValue { Restriction = new IdsRestriction() }, IfcValue.FromString(string.Empty)));

    [Test]
    public static void BoundsWithoutTolerance()
    {
        var r = new IdsRestriction { MinInclusive = "0.1", MaxInclusive = "0.5" };
        Assert.True(ValueMatcher.MatchesRestriction(r, IfcValue.FromReal(0.4)));
        Assert.False(ValueMatcher.MatchesRestriction(r, IfcValue.FromReal(0.5000001)));
        Assert.False(ValueMatcher.MatchesRestriction(r, IfcValue.FromString("0.4")));
    }

    [Test]
    public static void PatternsAreOred()
    {
        var r = new IdsRestriction();
        r.Patterns.Add("A.*");
        r.Patterns.Add("B.*");
        Assert.True(ValueMatcher.MatchesRestriction(r, IfcValue.FromString("Bx")));
    }
}

public static class ReaderTests
{
    [Test]
    [RequiresFixtures("ids/AGR_AR_v9.ids")]
    public static void AgrArV9LoadsWithoutErrors()
    {
        var r = IdsReader.Load(Paths.Fixture("ids", "AGR_AR_v9.ids"));
        Assert.True(r.CanRun, string.Join("\n", r.Diagnostics));
        var doc = Assert.NotNull(r.Document);
        Assert.Equal(14, doc.Specifications.Count);
        Assert.Equal(106, doc.RequirementCount);
        Assert.Equal(0, r.InvalidSpecifications.Count);
        Assert.Equal(1, doc.Specifications.Count(s => s.Cardinality == SpecificationCardinality.Required));
    }

    [Test]
    public static void BrokenXmlIsXmlError()
    {
        var r = IdsReader.Load(Encoding.UTF8.GetBytes("<ids xmlns=\"http://standards.buildingsmart.org/IDS\"><info>"));
        Assert.False(r.CanRun);
        Assert.True(r.Diagnostics.Any(d => d.Kind == DiagnosticKind.Xml));
    }

    [Test]
    public static void ClassificationWithoutSystemIsXsdError()
    {
        var xml = File.ReadAllText(Paths.Fixture("ids", "house_demo.ids")).Replace(
            "<classification><system><xs:restriction base=\"xs:string\"><xs:pattern value=\".*\"/></xs:restriction></system></classification>",
            "<classification/>");
        var r = IdsReader.Load(Encoding.UTF8.GetBytes(xml));
        Assert.False(r.CanRun);
        Assert.True(r.Diagnostics.Any(d => d.Kind == DiagnosticKind.Xsd), string.Join("\n", r.Diagnostics));
    }

    [Test]
    public static void ProhibitedSpecWithRequirementsIsInvalid()
    {
        const string xml = """
            <ids xmlns="http://standards.buildingsmart.org/IDS" xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <info><title>t</title></info>
              <specifications>
                <specification name="s" ifcVersion="IFC4">
                  <applicability minOccurs="0" maxOccurs="0"><entity><name><simpleValue>IFCWALL</simpleValue></name></entity></applicability>
                  <requirements><attribute><name><simpleValue>Name</simpleValue></name></attribute></requirements>
                </specification>
              </specifications>
            </ids>
            """;
        var r = IdsReader.Load(Encoding.UTF8.GetBytes(xml));
        Assert.True(r.CanRun);
        Assert.True(r.InvalidSpecifications.Contains(0));
    }

    [Test]
    public static void NonXsdPatternGivesCompatibilityWarning()
    {
        var r = IdsReader.Load(Paths.Fixture("ids", "pattern_test.ids"));
        Assert.True(r.CanRun, string.Join("\n", r.Diagnostics));
        Assert.True(r.Diagnostics.Any(d => d.Kind == DiagnosticKind.Compatibility));
    }
}

public static class EngineTests
{
    private static CheckObject Wall(int id, string? code, string? typeOverride = null, TypeOrigin origin = TypeOrigin.PredictedVerified)
    {
        var o = new CheckObject { Id = id, Key = Guid.NewGuid().ToString(), Name = "Стена " + id, NativeType = "Wall", GroupKey = "W", GroupDisplay = "Стена", IfcClass = "IFCWALL", PredefinedType = "STANDARD", ClassOrigin = ClassOrigin.Predicted };
        var ps = new PropertySetData { Name = "RusSet_Common" };
        var p = new PropertyData { Name = "RUS_MSSK_Element_Code", Source = "свойство Renga «Код МССК»", IfcType = typeOverride ?? "IFCLABEL", TypeOrigin = origin, State = code is null ? DataState.Empty : DataState.Value };
        if (code is not null)
        {
            p.Values.Add(IfcValue.FromString(code));
        }

        ps.Properties.Add(p);
        o.PropertySets.Add(ps);
        return o;
    }

    private static IdsLoadResult Agr() => IdsReader.Load(Paths.Fixture("ids", "AGR_AR_v9.ids"));

    private static SpecResult WallSpec(CheckRun run) => run.Specifications.Single(s => s.Specification.Name.Contains("IfcWall", StringComparison.Ordinal));

    [Test]
    [RequiresFixtures("ids/AGR_AR_v9.ids")]
    public static void PredictedLabelVsTextIsWarningNotFailure()
    {
        var model = new CheckModel { IsPrediction = true };
        model.Objects.Add(Wall(1, "ЭЛ 30 10 15"));
        var run = new IdsEngine().Run(Agr(), model);
        var code = WallSpec(run).Objects[0].Checks.First(c => c.Target == "RusSet_Common.RUS_MSSK_Element_Code");
        Assert.Equal(CheckStatus.Warning, code.Status);
        Assert.Equal(IssueKind.PredictedDataType, code.Issue);
    }

    [Test]
    [RequiresFixtures("ids/AGR_AR_v9.ids")]
    public static void PredictedTypeCanBeStrict()
    {
        var model = new CheckModel { IsPrediction = true };
        model.Objects.Add(Wall(1, "ЭЛ 30 10 15"));
        var run = new IdsEngine(new EngineOptions { PredictedDataTypeIsFailure = true }).Run(Agr(), model);
        Assert.Equal(CheckStatus.Fail, WallSpec(run).Objects[0].Checks.First(c => c.Target == "RusSet_Common.RUS_MSSK_Element_Code").Status);
    }

    [Test]
    [RequiresFixtures("ids/AGR_AR_v9.ids")]
    public static void WrongCodeAndEmptyCodeAreFailures()
    {
        var model = new CheckModel { IsPrediction = true };
        model.Objects.Add(Wall(1, "ЭЛ 99 99 99", "IFCTEXT"));
        model.Objects.Add(Wall(2, null, "IFCTEXT"));
        var run = new IdsEngine().Run(Agr(), model);
        var spec = WallSpec(run);
        Assert.Equal(SpecStatus.Fail, spec.Status);
        Assert.Equal(IssueKind.WrongValue, spec.Objects[0].Checks.First(c => c.Target == "RusSet_Common.RUS_MSSK_Element_Code").Issue);
        Assert.Equal(IssueKind.Empty, spec.Objects[1].Checks.First(c => c.Target == "RusSet_Common.RUS_MSSK_Element_Code").Issue);
    }

    [Test]
    [RequiresFixtures("ids/AGR_AR_v9.ids")]
    public static void MissingMappingIsReportedAsNoMapping()
    {
        var model = new CheckModel { IsPrediction = true };
        model.Objects.Add(Wall(1, "ЭЛ 30 10 15", "IFCTEXT"));
        var run = new IdsEngine().Run(Agr(), model);
        var name = WallSpec(run).Objects[0].Checks.First(c => c.Target == "RusSet_Common.RUS_Name");
        Assert.Equal(CheckStatus.Fail, name.Status);
        Assert.Equal(IssueKind.NoMapping, name.Issue);
        Assert.True(name.Message.StartsWith("нет маппинга", StringComparison.Ordinal));
    }

    [Test]
    [RequiresFixtures("ids/AGR_AR_v9.ids")]
    public static void RequiredBuildingSpecFailsWithoutBuilding()
    {
        var run = new IdsEngine().Run(Agr(), new CheckModel { IsPrediction = true });
        var building = run.Specifications.Single(s => s.Specification.Name.Contains("IfcBuilding", StringComparison.Ordinal));
        Assert.Equal(SpecStatus.Fail, building.Status);
        Assert.Equal(SpecStatus.NotApplicable, WallSpec(run).Status);
        Assert.Equal(OverallStatus.Fail, run.Overall);
    }

    [Test]
    [RequiresFixtures("models/House.json")]
    public static void UnsupportedFacetIsNeverPass()
    {
        var ids = IdsReader.Load(Paths.Fixture("ids", "house_demo.ids"));
        var model = FixtureLoader.Load(Paths.Fixture("models", "House.json"));
        var run = new IdsEngine().Run(ids, model);
        var classification = run.Specifications.Single(s => s.Specification.Name.StartsWith("S3", StringComparison.Ordinal));
        Assert.Equal(SpecStatus.Unsupported, classification.Status);
        Assert.Equal(OverallStatus.Fail, run.Overall);
    }

    [Test]
    [RequiresFixtures("ids/AGR_AR_v9.ids", "models/House.json")]
    public static void HouseIfcAgainstAgrMatchesIfctester()
    {
        // Эталон — ifctester 0.9.0 на том же House.ifc (docs/IDS_CHECKER_RESEARCH/agr/house_vs_agr_v9.txt).
        var run = new IdsEngine().Run(Agr(), FixtureLoader.Load(Paths.Fixture("models", "House.json")));
        var expected = new Dictionary<string, (int Applicable, bool Pass)>
        {
            ["Стена, перегородка"] = (48, false),
            ["Колонна, пилястра"] = (16, false),
            ["Лестница"] = (5, false),
            ["Окно, балконный блок"] = (19, false),
            ["Дверь, ворота, люк"] = (19, false),
            ["Перекрытие"] = (13, false),
            ["Объект"] = (1, false),
            ["Помещение"] = (0, true),
            ["Пандус, рампа"] = (0, true),
        };
        foreach (var (prefix, exp) in expected)
        {
            var s = run.Specifications.First(x => x.Specification.DisplayName.StartsWith(prefix, StringComparison.Ordinal));
            Assert.Equal(exp.Applicable, s.ApplicableCount, prefix);
            Assert.Equal(exp.Pass, s.Status is SpecStatus.Pass or SpecStatus.NotApplicable, prefix);
        }

        var rooms = run.Specifications.First(x => x.Specification.DisplayName.StartsWith("Помещение", StringComparison.Ordinal));
        Assert.Equal(13, rooms.ObjectsOfClass);
        Assert.True(rooms.Notes.Any(n => n.Contains("ни один не попал", StringComparison.Ordinal)));
    }
}

public static class ReportTests
{
    [Test]
    [RequiresFixtures("ids/AGR_AR_v9.ids", "models/House.json")]
    public static void AllReportsAreWritten()
    {
        var run = new IdsEngine().Run(IdsReader.Load(Paths.Fixture("ids", "AGR_AR_v9.ids")), FixtureLoader.Load(Paths.Fixture("models", "House.json")));
        var dir = Path.Combine(Path.GetTempPath(), "RengaIdsCheckerTests");
        Directory.CreateDirectory(dir);
        Reports.JsonReport.Write(run, Path.Combine(dir, "report.json"));
        Reports.CsvReport.Write(run, Path.Combine(dir, "report.csv"));
        Reports.HtmlReport.Write(run, Path.Combine(dir, "report.html"));
        Reports.XlsxReport.Write(run, Path.Combine(dir, "report.xlsx"));
        foreach (var f in new[] { "report.json", "report.csv", "report.html", "report.xlsx" })
        {
            Assert.True(new FileInfo(Path.Combine(dir, f)).Length > 500, f);
        }

        var groups = Reports.ReportBuilder.Groups(run, s => s == CheckStatus.Fail);
        Assert.True(groups.Count > 0 && groups.Count < run.Count(CheckStatus.Fail), "строки группируются");
    }
}
