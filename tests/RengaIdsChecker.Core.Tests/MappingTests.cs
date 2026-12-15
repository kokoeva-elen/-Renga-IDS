using RengaIdsChecker.Core.Engine;
using RengaIdsChecker.Core.Ids;
using RengaIdsChecker.Core.Mapping;
using RengaIdsChecker.Core.Model;

namespace RengaIdsChecker.Core.Tests;

public static class MappingTests
{
    private static readonly Guid Wall = Guid.Parse("4329112A-6B65-48D9-9DA8-ABF1F8F36327");      // Renga.EntityTypes.Wall
    private static readonly Guid Door = Guid.Parse("1CFBA99C-01E7-4078-AE1A-3E2FF0673599");      // Renga.EntityTypes.Door
    private static readonly Guid DoorCat = Guid.Parse("80C34EED-5232-4CD7-8925-177EE02934D8");   // Renga.DoorCategories.Door
    private static readonly Guid ObjectName = Guid.Parse("A4BC7F50-463E-48F6-B829-795D4E0A1160"); // Renga.Parameters.ObjectName
    private static readonly Guid MsskCode = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid Width = Guid.Parse("D74737A8-DFCE-4966-B044-2C20AE9F52FB");

    [Test]
    public static void IfcGuidMatchesIfcOpenShell()
    {
        // Синтетические контрольные GUID в алфавите IFC.
        Assert.Equal("004I8pH5LcTuYPghlCtUx$", IfcGuid.Compress(Guid.ParseExact("00112233445566778899aabbccddeeff", "N")));
        Assert.Equal("004I8pH5LcTuYPghlCtUu0", IfcGuid.Compress(Guid.ParseExact("00112233445566778899aabbccddee00", "N")));
        Assert.True(IfcGuid.TryExpand("3$$$$$$$$$$$$$$$$$$$$$", out var g));
        Assert.Equal("ffffffffffffffffffffffffffffffff", g.ToString("N"));
    }

    [Test]
    [RequiresFixtures("mapping/export_type.json")]
    public static void DefaultTypeMappingResolvesWallAndDoor()
    {
        var t = TypeMappingFile.Load(Paths.Fixture("mapping", "export_type.json"));
        var (wall, amb) = t.Resolve(Wall, null);
        Assert.Equal("IfcWall", wall!.IfcClass);
        Assert.Equal("STANDARD", wall.PredefinedType);
        Assert.False(amb);

        var (door, ambiguous) = t.Resolve(Door, null);
        Assert.Equal("IfcDoor", door!.IfcClass);
        Assert.True(ambiguous, "без категории дверь неоднозначна (IfcDoor / IfcOpeningElement)");
        var (door2, amb2) = t.Resolve(Door, DoorCat);
        Assert.Equal("IfcDoor", door2!.IfcClass);
        Assert.False(amb2);
    }

    [Test]
    [RequiresFixtures("mapping/export_attr_qto_pset.json")]
    public static void DefaultAttributeMappingHasWallCommon()
    {
        var a = AttributeMappingFile.Load(Paths.Fixture("mapping", "export_attr_qto_pset.json"));
        var sets = a.For("IFCWALL", "STANDARD").SelectMany(m => m.Mapping.Sets).Select(s => s.Set).ToList();
        Assert.True(sets.Contains("Pset_WallCommon"));
        Assert.True(sets.Contains("Qto_WallBaseQuantities"));
        var pipe = a.Classes["IfcPipeSegment"].Sets.SelectMany(s => s.Properties).First(p => p.Property == "InnerDiameter");
        Assert.Equal(MappingSourceKind.StyleReference, pipe.Source.Kind);
    }

    private static RengaObjectInfo FakeWall(int id, string? code, double widthM)
    {
        return new RengaObjectInfo
        {
            Id = id,
            UniqueId = "00112233-4455-6677-8899-aabbccddeeff",
            Name = "Стена " + id,
            ObjectType = Wall,
            ObjectTypeName = "Wall",
            GroupKey = "style-1",
            GroupDisplay = "Стена 400",
            Read = g =>
                g == ObjectName ? new RengaValue(RengaValueOrigin.Parameter, "параметр «Имя»", "String", true, IfcValue.FromString("Стена " + id))
                : g == MsskCode ? new RengaValue(RengaValueOrigin.Property, "свойство «Код МССК»", "String", code is not null, code is null ? null : IfcValue.FromString(code))
                : g == Width ? new RengaValue(RengaValueOrigin.Quantity, "количество «Толщина»", "Length", true, IfcValue.FromReal(widthM))
                : null,
        };
    }

    [Test]
    [RequiresFixtures("mapping/agr_russet_sample.json", "mapping/export_type.json", "ids/AGR_AR_v9.ids")]
    public static void PreCheckOnAgrIdsWithSampleMapping()
    {
        var builder = new PreCheckModelBuilder(
            AttributeMappingFile.Load(Paths.Fixture("mapping", "agr_russet_sample.json")),
            TypeMappingFile.Load(Paths.Fixture("mapping", "export_type.json")));
        var model = builder.Build(new[] { FakeWall(1, "ЭЛ 30 10 15", 0.4), FakeWall(2, null, 0.2) }, "тест");
        Assert.Equal("IFCWALL", model.Objects[0].IfcClass);
        Assert.Equal("004I8pH5LcTuYPghlCtUx$", model.Objects[0].Attributes["GlobalId"].Value!.Value.Text);

        var run = new IdsEngine().Run(IdsReader.Load(Paths.Fixture("ids", "AGR_AR_v9.ids")), model);
        var wall = run.Specifications.Single(s => s.Specification.Name.Contains("IfcWall", StringComparison.Ordinal));
        Assert.Equal(SpecStatus.Fail, wall.Status);

        var c1 = wall.Objects[0].Checks;
        Assert.Equal(CheckStatus.Warning, c1.First(c => c.Target == "RusSet_Common.RUS_MSSK_Element_Code").Status); // IfcLabel вместо IfcText
        Assert.Equal(IssueKind.NoSource, c1.First(c => c.Target == "RusSet_Common.RUS_MSSK_Element_Name").Issue);   // свойство не назначено
        Assert.Equal(IssueKind.NoMapping, c1.First(c => c.Target == "RusSet_Location.RUS_Object").Issue);
        Assert.Equal(IssueKind.PredictedDataType, c1.First(c => c.Target == "RusSet_Quantities.RUS_Thickness").Issue); // длина, а нужен IFCREAL

        var c2 = wall.Objects[1].Checks.First(c => c.Target == "RusSet_Common.RUS_MSSK_Element_Code");
        Assert.Equal(IssueKind.Empty, c2.Issue);
        Assert.True(c2.Message.Contains("свойство «Код МССК»", StringComparison.Ordinal), c2.Message);
    }
}
