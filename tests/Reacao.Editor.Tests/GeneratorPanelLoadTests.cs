using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Para onde vai a carga dos panos que cada gerador cria, conferido à mão: não basta a soma fechar, a carga tem de chegar
/// às barras que a recebem de fato (terça, longarina, secundária). O galpão simples está em <see cref="ShedPanelLoadTests"/>.
/// </summary>
public sealed class GeneratorPanelLoadTests(ITestOutputHelper output)
{
    private static Section S(string d) => (ProfileCatalogs.FindAll(d).FirstOrDefault(p => p.Designation == d) ?? ProfileCatalogs.FindAll(d).First()).ToCoreSection();

    // Força total (kN) que 1 kN/m² no pano leva a cada grupo de barras.
    private Dictionary<string, double> Totals(ModelDocument d, LoadPanel panel, Func<ModelDocument, int, string> key)
    {
        var r = PanelLoadDistribution.Distribute(ModelBridge.ToModel(d), panel, new PanelLoad(panel.Id, -1.0));
        Assert.Equal(0, r.Unassigned, 6);
        var totals = r.Loads.GroupBy(l => key(d, l.Member.Id)).ToDictionary(g => g.Key,
            g => g.Sum(l => -(l.StartValue + l.EndValue) / 2 * ((l.EndPosition ?? l.Member.Length) - l.StartPosition)));
        output.WriteLine($"pano {panel.Id} {panel.Name}: " + string.Join(", ", totals.Select(x => $"{x.Key} {x.Value:0.00}")));
        return totals;
    }

    private static string Criterion(ModelDocument d, int id) => d.Members[id].Criterion?.Name ?? "(sem critério)";

    private static string Role(ModelDocument d, int id) => (d.Members[id].Design?.Role ?? MemberRole.Generic).ToString();

    [Fact]
    public void Predio_de_aco_leva_o_piso_as_secundarias_e_as_vigas_em_Y()
    {
        // Vão de 6 m (X) × 8 m (Y), 2 secundárias: a fôrma vence 2 m em X. Cada secundária leva 2 m × 8 m = 16 kN; cada viga
        // em Y do eixo, 1 m × 8 m = 8 kN; as principais em X, paralelas à fôrma, nada direto (recebem das secundárias).
        var d = GeneratorEdits.SteelBuilding(new Vec3(0, 0, 0), [6], [8], [3.5], S("HP 310 x 110,0"), S("W 460 x 60,0"), S("W 360 x 51,0"),
            S("W 200 x 26,6"), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned, secondaries: 2).Apply(ModelDocument.Empty());
        var t = Totals(d, Assert.Single(d.LoadPanels.Values, p => p.Outline.All(v => Math.Abs(v.Z - 3.5) < 1e-9)), Criterion);
        Assert.Equal(2 * 16, t.GetValueOrDefault("Prédio · vigas secundárias"), 1);
        Assert.Equal(2 * 8, t.GetValueOrDefault("Prédio · vigas em Y"), 1);
        Assert.Equal(0, t.GetValueOrDefault("Prédio · vigas principais"), 6);
        Assert.Equal(48, t.Values.Sum(), 6);

        // Fachada y = 0 (6 m × 3,5 m = 21 kN), com o X de contraventamento no plano: a pressão vai só aos pilares e à viga
        // principal do topo; o X e as secundárias, nada. Quatro fachadas, um pano cada, entram no vento.
        Assert.Equal(5, d.LoadPanels.Count);
        Assert.Contains(d.Members.Values, m => m.Design?.Role == MemberRole.Brace && Math.Abs(m.Start.Y) < 1e-9 && Math.Abs(m.End.Y) < 1e-9);
        var f = Totals(d, d.LoadPanels.Values.Single(p => p.Outline.All(v => Math.Abs(v.Y) < 1e-9)), Role);
        Assert.Equal(21, f.GetValueOrDefault("Column") + f.GetValueOrDefault("Beam"), 6);
        Assert.Equal(0, f.GetValueOrDefault("Brace"), 9);
        Assert.Equal(21, f.Values.Sum(), 6);
    }

    [Fact]
    public void Portico_espacial_leva_a_laje_as_quatro_vigas_pelas_charneiras_e_a_fachada_a_vigas_e_pilares()
    {
        // Laje de 6 m × 8 m apoiada nas quatro vigas (NBR 6118:2023, 14.7.6.1, charneiras a 45°): cada viga de 6 m leva o
        // triângulo 6·3/2 = 9 kN; cada viga de 8 m, o trapézio (48 − 18)/2 = 15 kN.
        var w = SampleModels.Frame().Members.First();
        var d = GeneratorEdits.SpaceFrame(new Vec3(0, 0, 0), [6], [8], [3], w.Section, w.Section, w.Material, SupportType.Fixed, loadPanels: true)
            .Apply(ModelDocument.Empty());
        var floor = d.LoadPanels.Values.Single(p => p.Outline.All(v => Math.Abs(v.Z - 3) < 1e-9));
        var model = ModelBridge.ToModel(d);
        string Length(ModelDocument doc, int id) => $"{model.Members.First(m => m.Id == id).Length:0}";
        var t = Totals(d, floor, Length);
        Assert.Equal(2 * 9, t.GetValueOrDefault("6"), 0);
        Assert.Equal(2 * 15, t.GetValueOrDefault("8"), 0);
        Assert.Equal(0, t.GetValueOrDefault("3"), 6); // pilares fora do plano da laje

        // Fachada de 6 m × 3 m entre dois pilares e duas vigas (a de baixo é a base, sem viga): pilares e viga de cima.
        var facade = d.LoadPanels.Values.First(p => p.Outline.All(v => Math.Abs(v.Y) < 1e-9));
        var f = Totals(d, facade, Role);
        Assert.Equal(18, f.Values.Sum(), 6);
    }

    private static ModelDocument Shed(int naves, GeneratorEdits.ShedCrane? crane = null, double mezzanine = 0)
    {
        var w = SampleModels.Frame().Members.First();
        return GeneratorEdits.Shed(new Vec3(0, 0, 0), 20, [6, 6, 6], 8, 10, 4, w.Section, w.Section, w.Section, w.Section, w.Material,
            SupportType.Fixed, loadPanels: true, sagRods: 1, girtSpaces: 4, gableEnds: true, naves: naves, crane: crane,
            mezzanineWidth: mezzanine, mezzanineHeight: mezzanine > 0 ? 3.5 : 0).Apply(ModelDocument.Empty());
    }

    private void RoofsAndWallsGoToPurlins(ModelDocument d)
    {
        foreach (var panel in d.LoadPanels.Values.Where(p => p.Name != "Piso do mezanino"))
        {
            var t = Totals(d, panel, Role);
            var area = PlaneGeometry.Area(panel.Outline);
            var gable = panel.Name!.StartsWith("Oitão");
            // Água e parede: tudo nas terças e longarinas. Oitão: longarinas e, acima da última, a viga do pórtico da ponta.
            Assert.Equal(area, t.GetValueOrDefault("Purlin") + (gable ? t.GetValueOrDefault("Beam") : 0), 1);
            Assert.Equal(0, t.GetValueOrDefault("Column"), 6);
            Assert.Equal(0, t.GetValueOrDefault("Tie"), 6);
            Assert.Equal(0, t.GetValueOrDefault("Brace"), 6);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Galpao_de_varias_naves_leva_aguas_e_paredes_as_tercas_e_longarinas(int naves)
    {
        // Cada água de 18 m × √(10² + 2²) m e cada parede de 18 m × 8 m vão inteiras às terças e longarinas, também na fila
        // do meio, onde a terça do beiral recebe das duas águas vizinhas e a escora a meia altura não entra.
        var d = Shed(naves);
        Assert.Equal(2 * naves + 2 + 2 * naves, d.LoadPanels.Count);
        RoofsAndWallsGoToPurlins(d);
    }

    [Fact]
    public void Galpao_com_ponte_e_mezanino_nao_leva_a_parede_ao_consolo_viga_de_rolamento_nem_mezanino()
    {
        var annexes = Reacao.Codes.Nbr.Nbr6120.Edition2019.Rules.Annexes;
        var wheels = new Reacao.Codes.Nbr.CraneWheels([0.0, 2.5], 55, 20, annexes.CraneVerticalImpact(Reacao.Codes.Nbr.CraneOperation.PendantOrRemote),
            annexes.CraneTransverseForce(Reacao.Codes.Nbr.CraneOperation.PendantOrRemote, 100, 15).Force, annexes.CraneLongitudinalForce(2 * 55));
        var d = Shed(1, new GeneratorEdits.ShedCrane(6.0, S("W 360 x 44,6"), wheels), mezzanine: 6);
        RoofsAndWallsGoToPurlins(d);
        // O piso do mezanino vai inteiro às vigas do mezanino.
        var floor = d.LoadPanels.Values.Single(p => p.Name == "Piso do mezanino");
        var f = Totals(d, floor, Role);
        Assert.Equal(PlaneGeometry.Area(floor.Outline), f.GetValueOrDefault("Beam"), 1);
        Assert.Equal(0, f.GetValueOrDefault("Column") + f.GetValueOrDefault("Purlin"), 6);
    }
}
