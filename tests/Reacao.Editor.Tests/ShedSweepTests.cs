using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Varredura do gerador de galpão: vãos de 10 a 40 m, pés-direitos, inclinações, módulos e pressões de vento diferentes.
/// Em cada um, a troca pelo mais leve (com flecha e deslocamento do topo H/300) termina com todas as barras atendendo
/// e a taxa de aço numa faixa de sanidade.
/// </summary>
/// <remarks>
/// Cargas como em <see cref="GeneratedShedOptimizeTests"/>: telha 0,15 kN/m², sobrecarga 0,25 kN/m² (ABNT NBR 8800:2024,
/// B.5.1), fechamento 0,10 kN/m², vento com coeficientes redondos sobre a pressão q. Deslocamento do topo dos pilares
/// H/300 e flechas L/180 (terças) e L/250 (vigas de cobertura), ABNT NBR 8800:2024, Tabela C.1. A faixa da taxa só
/// pega um resultado absurdo; não é valor de referência.
/// </remarks>
public sealed class ShedSweepTests(ITestOutputHelper output)
{
    // Designação exata: "Ue 150 x 60 x 20 x 2,00" é a série da ABNT NBR 6355 (até 300 mm); "UE" em caixa alta são as de fabricante.
    private static Section S(string d) => (ProfileCatalogs.FindAll(d).FirstOrDefault(p => p.Designation == d) ?? ProfileCatalogs.FindAll(d).First()).ToCoreSection();

    internal static ModelDocument Shed(double span, double bay, int bays, double eave, double slope, double q)
    {
        var ridge = eave + slope * span / 2;
        var rafter = Math.Sqrt(span * span / 4 + (ridge - eave) * (ridge - eave));
        var purlinSpaces = (int)Math.Ceiling(rafter / 2.2);
        var girtSpaces = (int)Math.Ceiling(eave / 2.2);
        var spacing = rafter / purlinSpaces;
        var gs = eave / girtSpaces;
        var length = bay * bays;
        var doc = GeneratorEdits.Shed(new Vec3(0, 0, 0), span, Enumerable.Repeat(bay, bays).ToList(), eave, ridge, purlinSpaces,
            S("W 310 x 38,7"), S("W 310 x 32,7"), S("Ue 150 x 60 x 20 x 2,00"), S("Redondo 12,70"), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned,
            sagRods: bay > 6.5 ? 2 : 1, sagRod: S("Redondo 12,70"), girtSpaces: girtSpaces, girt: S("Ue 150 x 60 x 20 x 2,00"), gableEnds: true,
            gablePost: S("W 200 x 15,0"), simplySupportedPurlins: true).Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(doc);
        bool Purlin(Member x) => x.Design?.Role == MemberRole.Purlin && x.RollAngle == 0;
        bool Girt(Member x) => x.Design?.Role == MemberRole.Purlin && x.RollAngle != 0;
        bool SideGirt(Member x, double xw) => Girt(x) && Math.Abs(x.Start.X - xw) < 1e-6 && Math.Abs(x.End.X - xw) < 1e-6;
        bool GableGirt(Member x, double yw) => Girt(x) && Math.Abs(x.Start.Y - yw) < 1e-6 && Math.Abs(x.End.Y - yw) < 1e-6;
        var members = m.Members.ToList();
        void Case(string name, LoadNature nature, Func<Member, (LoadDirection, double)?> f, bool sw = false)
        {
            var c = new LoadCase(name, sw) { Nature = nature };
            foreach (var x in members)
                if (f(x) is { } l)
                    c.Add(new MemberUniformLoad(x, l.Item1, l.Item2));
            m.AddLoadCase(c);
        }

        Case("G", LoadNature.Permanent, x => Purlin(x) ? (LoadDirection.GlobalZ, -0.15 * spacing) : Girt(x) ? (LoadDirection.GlobalZ, -0.10 * gs) : null, sw: true);
        Case("Q", LoadNature.Variable, x => Purlin(x) ? (LoadDirection.GlobalZ, -0.25 * spacing) : null);
        Case("V0", LoadNature.Variable, x => Purlin(x) ? (LoadDirection.GlobalZ, 1.0 * q * spacing)
            : SideGirt(x, 0) ? (LoadDirection.GlobalX, 0.7 * q * gs) : SideGirt(x, span) ? (LoadDirection.GlobalX, 0.5 * q * gs) : null);
        Case("V90", LoadNature.Variable, x => Purlin(x) ? (LoadDirection.GlobalZ, 0.8 * q * spacing)
            : GableGirt(x, 0) ? (LoadDirection.GlobalY, 0.7 * q * gs) : GableGirt(x, length) ? (LoadDirection.GlobalY, 0.5 * q * gs)
            : SideGirt(x, 0) ? (LoadDirection.GlobalX, -0.7 * q * gs) : SideGirt(x, span) ? (LoadDirection.GlobalX, 0.7 * q * gs) : null);
        var d = ModelBridge.FromModel(m);
        int K(int i) => d.LoadCases[i].Key;
        d = PropertyEdits.AddCombination("ELU 01 — 1,25 G + 1,5 Q", [new(K(0), 1.25), new(K(1), 1.5)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 02 — 1,0 G + 1,4 V0", [new(K(0), 1.0), new(K(2), 1.4)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 03 — 1,0 G + 1,4 V90", [new(K(0), 1.0), new(K(3), 1.4)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 01 — G + Q", [new(K(0), 1.0), new(K(1), 1.0)]).Apply(d);
        // Frequente do vento (ψ1 = 0,3, NBR 8681) para o deslocamento do topo.
        d = PropertyEdits.AddCombination("ELS 02 — G + 0,3 V0", [new(K(0), 1.0), new(K(2), 0.3)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 03 — G + 0,3 V90", [new(K(0), 1.0), new(K(3), 0.3)]).Apply(d);
        return d;
    }

    [Theory]
    [InlineData(10, 5, 3, 4, 0.10, 0.40, 30)]
    [InlineData(15, 6, 4, 6, 0.10, 0.50, 30)]
    [InlineData(20, 6, 3, 5, 0.25, 0.35, 30)]
    [InlineData(25, 6, 5, 8, 0.10, 0.60, 40)]
    [InlineData(30, 7, 4, 8, 0.15, 0.70, 45)]
    // Pórtico de alma cheia de 40 m com base rotulada e vento forte: pesado (≈ 58 kg/m²); na prática vai treliça ou base engastada.
    [InlineData(40, 6, 5, 10, 0.10, 0.80, 65)]
    public void Galpao_otimizado_atende(double span, double bay, int bays, double eave, double slope, double q, double maxRate)
    {
        var doc = Shed(span, bay, bays, eave, slope, q);
        var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), maxAnalyses: 8, driftRatio: 300, cancellationToken: TestContext.Current.CancellationToken);
        foreach (var g in r.Groups)
            output.WriteLine($"{g.Name}: {g.Before} -> {g.After}, {g.Utilization:P0} {(g.Ok ? "" : "NÃO ATENDE")}");
        output.WriteLine($"análises {r.Analyses}, convergiu {r.Converged}, deslocamento {r.Drift:P0} do limite");
        Assert.All(r.Groups, g => Assert.True(g.Ok, g.Name));

        var after = new DocumentHistory(doc);
        Assert.True(after.Execute(r.Edit));
        var forces = GroupOptimizer.Analyze(after.Current)!;
        var model = ModelBridge.ToModel(after.Current);
        var results = GroupOptimizer.Steel(model).Check(model, forces, after.Current.Members.Keys.ToList(), TestContext.Current.CancellationToken);
        var bad = results.Where(x => !(x.Status == CheckStatus.Ok || x.Notes.All(n => n.Id == "SEM_ESFORCOS"))).ToList();
        foreach (var x in bad.Take(8))
            output.WriteLine($"  {x.MemberId} {model.Members.First(mm => mm.Id == x.MemberId).Design?.Role} {after.Current.Members[x.MemberId].Section.Name}: {x.Status} {x.Utilization:P0} "
                + string.Join(" | ", x.Checks.Where(c => c.Utilization > 1).Select(c => $"{c.Id} {c.Utilization:P0}")) + " " + string.Join(" | ", x.Notes.Where(n => n.Id != "NBR14762_KL_NOMINAL").Select(n => n.Id)));
        var mass = Catalogs.Quantities.Quantities.Of(after.Current.Members.Values).Sum(l => l.Mass);
        output.WriteLine($"{mass:0} kg, {mass / (span * bay * bays):0.0} kg/m², {bad.Count} barras não atendem");
        Assert.Empty(bad);
        Assert.InRange(mass / (span * bay * bays), 8, maxRate);
    }
}
