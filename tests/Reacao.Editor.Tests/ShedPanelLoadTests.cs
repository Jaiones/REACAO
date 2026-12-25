using System.Numerics;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

public sealed class ShedPanelLoadTests(ITestOutputHelper output)
{
    // Galpão de 20 m, 3 módulos de 6 m, pilar 6 m, cumeeira 8 m, 4 trechos de terça por água, 3 de longarina, oitões.
    private static ModelDocument Shed(int girtSpaces = 3)
    {
        var w = SampleModels.Frame().Members.First();
        return GeneratorEdits.Shed(new Vec3(0, 0, 0), 20, [6, 6, 6], 6, 8, 4, w.Section, w.Section, w.Section, w.Section, w.Material,
            SupportType.Fixed, loadPanels: true, sagRods: 1, girtSpaces: girtSpaces, gableEnds: true).Apply(ModelDocument.Empty());
    }

    private static Dictionary<MemberRole, double> ByRole(ModelDocument d, LoadPanel panel)
    {
        var model = ModelBridge.ToModel(d);
        var r = PanelLoadDistribution.Distribute(model, panel, new PanelLoad(panel.Id, -1.0));
        Assert.Equal(0, r.Unassigned, 6);
        return r.Loads.GroupBy(l => l.Member.Design?.Role ?? MemberRole.Generic).ToDictionary(g => g.Key,
            g => g.Sum(l => -(l.StartValue + l.EndValue) / 2 * ((l.EndPosition ?? l.Member.Length) - l.StartPosition)));
    }

    [Fact]
    public void Carga_da_agua_vai_toda_para_as_tercas()
    {
        // Conta à mão: a telha vence o vão entre terças e se apoia só nelas; 1 kN/m² numa água de 18 m × √(10² + 2²) m
        // dá 18·√104 = 183,6 kN, todos nas terças, nada direto nas vigas do pórtico nem nos tirantes do X.
        var d = Shed();
        var roof = d.LoadPanels.Values.Single(p => p.Outline.All(v => v.Z >= 6 - 1e-9) && p.Outline.Any(v => v.X < 1e-9));
        var by = ByRole(d, roof);
        output.WriteLine(string.Join(", ", by.Select(x => $"{x.Key} {x.Value:0.0}")));
        Assert.Equal(18 * Math.Sqrt(104), by.GetValueOrDefault(MemberRole.Purlin), 1);
        Assert.Equal(0, by.GetValueOrDefault(MemberRole.Beam), 6);
        Assert.Equal(0, by.GetValueOrDefault(MemberRole.Tie), 6);

        // Cada terça interna leva a faixa de telha entre as vizinhas: 1 kN/m² × √104/4 m = 2,55 kN/m nos 18 m da linha;
        // as do beiral e da cumeeira, metade.
        var r = PanelLoadDistribution.Distribute(ModelBridge.ToModel(d), roof, new PanelLoad(roof.Id, -1.0));
        var lines = r.Loads.GroupBy(l => Math.Round((l.Member.Start.Z + l.Member.End.Z) / 2, 3)).OrderBy(g => g.Key)
            .Select(g => g.Sum(l => -(l.StartValue + l.EndValue) / 2 * ((l.EndPosition ?? l.Member.Length) - l.StartPosition))).ToList();
        output.WriteLine(string.Join(", ", lines.Select(x => $"{x:0.00}")));
        Assert.Equal(5, lines.Count);
        // A grade do pano (200 células no lado maior) reparte as faixas com até ~3 % de diferença; o total é exato.
        var strip = 18 * Math.Sqrt(104) / 4;
        Assert.All(lines.Skip(1).Take(3), x => Assert.InRange(x, 0.96 * strip, 1.04 * strip));
        Assert.InRange(lines[0], 0.48 * strip, 0.52 * strip);
        Assert.InRange(lines[4], 0.48 * strip, 0.52 * strip);
    }

    [Fact]
    public void Carga_da_parede_vai_para_as_longarinas()
    {
        // Parede lateral de 18 m × 6 m com longarinas a 2 e 4 m e a terça do beiral a 6 m: 108 kN nas longarinas e na terça
        // (tipo terça), nada nos pilares nem no X. Sem longarinas a parede vai aos pilares e à terça do beiral, nunca ao X.
        var d = Shed();
        var wall = d.LoadPanels.Values.Single(p => p.Outline.All(v => Math.Abs(v.X) < 1e-9));
        var by = ByRole(d, wall);
        output.WriteLine(string.Join(", ", by.Select(x => $"{x.Key} {x.Value:0.0}")));
        Assert.Equal(108, by.GetValueOrDefault(MemberRole.Purlin), 1);
        Assert.Equal(0, by.GetValueOrDefault(MemberRole.Column), 6);
        Assert.Equal(0, by.GetValueOrDefault(MemberRole.Tie), 6);

        var bare = Shed(girtSpaces: 0);
        var open = bare.LoadPanels.Values.Single(p => p.Outline.All(v => Math.Abs(v.X) < 1e-9));
        var byOpen = ByRole(bare, open);
        output.WriteLine(string.Join(", ", byOpen.Select(x => $"{x.Key} {x.Value:0.0}")));
        Assert.Equal(108, byOpen.Values.Sum(), 1);
        Assert.Equal(0, byOpen.GetValueOrDefault(MemberRole.Tie), 6);
    }

    [Fact]
    public void Carga_do_oitao_vai_para_as_longarinas_e_vigas_da_ponta()
    {
        var d = Shed();
        var gable = d.LoadPanels.Values.Single(p => p.Outline.All(v => Math.Abs(v.Y) < 1e-9));
        var by = ByRole(d, gable);
        output.WriteLine(string.Join(", ", by.Select(x => $"{x.Key} {x.Value:0.0}")));
        Assert.Equal(20 * 6 + 20 * 2 / 2.0, by.Values.Sum(), 1);
        Assert.Equal(0, by.GetValueOrDefault(MemberRole.Tie), 6);
        Assert.Equal(0, by.GetValueOrDefault(MemberRole.Column), 6);
    }
}
