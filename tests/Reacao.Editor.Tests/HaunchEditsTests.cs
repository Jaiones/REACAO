using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Mísulas por cota pela tela (roadmap 4.6c). As seções vêm de <see cref="ConcreteSections.HaunchStations"/> (4.6b,
/// testado no catálogo); aqui se confere a geometria em solução fechada: viga Ret 20x50 de 6 m, mísula de 1 m com
/// 30 cm a mais no início, em 4 trechos, dá h = 80, 72,5, 65, 57,5 e 50 cm a cada 0,25 m.
/// </summary>
public class HaunchEditsTests
{
    private static (ModelDocument Doc, int Id) Beam(string section = "Ret 20x50")
    {
        Assert.True(ConcreteSections.TryParse(section, out var p));
        var d = DrawEdits.AddMember(new Vec3(0, 0, 3), new Vec3(6, 0, 3), p!.ToCoreSection(), Concrete.FromFck(30).ToCoreMaterial())
            .Apply(ModelDocument.Empty());
        return (d, d.Members.Keys.Single());
    }

    private static double H(Section s)
    {
        Assert.True(ConcreteSections.TryParse(s.Name, out var p));
        return p!.Dimensions["h"];
    }

    [Fact]
    public void Start_haunch_builds_the_stations_and_reads_back()
    {
        var (d, id) = Beam();
        d = HaunchEdits.Set([id], startLength: 1, startDepth: 300).Apply(d);
        var m = d.Members[id];

        var profile = m.SectionProfile();
        Assert.Equal([0, 0.25, 0.5, 0.75, 1, 6], profile.Select(s => Math.Round(s.Position, 9)));
        Assert.Equal([800, 725, 650, 575, 500, 500], profile.Select(s => H(s.Section)));
        Assert.Equal("Ret 20x50", m.SectionAtEnd!.Name);

        var (span, start, end) = HaunchEdits.Read(m)!.Value;
        Assert.Equal("Ret 20x50", span.Designation);
        Assert.Equal(new Haunch(1, 300), start);
        Assert.True(end.IsNone);
    }

    [Fact]
    public void One_dimension_gets_the_default_and_zero_removes_the_haunch()
    {
        var (d, id) = Beam();
        d = HaunchEdits.Set([id], endLength: 1.5).Apply(d);
        Assert.Equal(new Haunch(1.5, 250), HaunchEdits.Read(d.Members[id])!.Value.End); // h/2 do vão
        d = HaunchEdits.Set([id], startDepth: 200).Apply(d);
        Assert.Equal(new Haunch(1, 200), HaunchEdits.Read(d.Members[id])!.Value.Start); // L/6

        d = HaunchEdits.Set([id], startLength: 0, endDepth: 0).Apply(d);
        var m = d.Members[id];
        Assert.True(m.IsPrismatic);
        Assert.Equal("Ret 20x50", m.Section.Name);
    }

    [Fact]
    public void Haunches_longer_than_the_member_are_refused_and_steel_is_left_alone()
    {
        var (d, id) = Beam();
        Assert.Throws<ArgumentException>(() => HaunchEdits.Set([id], startLength: 4, startDepth: 100, endLength: 3, endDepth: 100).Apply(d));

        var steel = DrawEdits.AddMember(new Vec3(0, 0, 0), new Vec3(4, 0, 0), SampleModels.Frame().Members.First().Section, SteelGrades.MR250.ToCoreMaterial())
            .Apply(ModelDocument.Empty());
        var sid = steel.Members.Keys.Single();
        Assert.Null(HaunchEdits.Read(steel.Members[sid]));
        Assert.Equal(steel.Members[sid], HaunchEdits.Set([sid], startLength: 1, startDepth: 100).Apply(steel).Members[sid]);
    }
}
