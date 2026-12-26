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
/// Galpão completo saído do gerador (pórticos, terças e longarinas com correntes, oitões com pilaretes, X de barra
/// redonda) com cargas de cobertura e vento simplificadas, passado pela troca pelo mais leve por grupo: depois de aceitar,
/// todas as barras atendem com os esforços recalculados e a taxa de aço fica na faixa usual de galpão leve.
/// </summary>
/// <remarks>
/// Cargas: telha e acessórios 0,15 kN/m² e sobrecarga de cobertura 0,25 kN/m² (ABNT NBR 8800:2024, B.5.1), fechamento
/// lateral 0,10 kN/m², pressão dinâmica q = 0,5 kN/m² com coeficientes redondos (0,7 barlavento, 0,5 sotavento,
/// 1,0 e 0,8 de sucção na cobertura), sem a NBR 6123 completa. Combinações da ABNT NBR 8681 com γ_g = 1,25 ou 1,0,
/// γ_q = 1,5 e γ_w = 1,4. A faixa de 12 a 30 kg/m² é só um teste de sanidade da taxa (galpão leve de 20 m de vão), não
/// um valor de referência.
/// </remarks>
public sealed class GeneratedShedOptimizeTests(ITestOutputHelper output)
{
    private static Section S(string d) => ProfileCatalogs.FindAll(d).First().ToCoreSection();

    private static ModelDocument Shed()
    {
        const double span = 20, length = 12, eave = 6, ridge = 7.5, q = 0.5;
        var doc = GeneratorEdits.Shed(new Vec3(0, 0, 0), span, [6, 6], eave, ridge, 4,
            S("W 310 x 38,7"), S("W 310 x 32,7"), S("Ue 150 x 60 x 20 x 2,00"), S("Redondo 12,70"), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned,
            sagRods: 1, sagRod: S("Redondo 12,70"), girtSpaces: 2, girt: S("Ue 150 x 60 x 20 x 2,00"), gableEnds: true, gablePost: S("W 200 x 15,0"), simplySupportedPurlins: true).Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(doc);
        var spacing = Math.Sqrt(10 * 10 + 1.5 * 1.5) / 4;
        // Longarina deitada (90° ou 270°); a terça só inclina com a água.
        bool Girt(Member x) => x.Design?.Role == MemberRole.Purlin && Math.Abs(Math.Sin(x.RollAngle)) > 0.5;
        bool Purlin(Member x) => x.Design?.Role == MemberRole.Purlin && !Girt(x);
        bool SideGirt(Member x, double xw) => Girt(x) && Math.Abs(x.Start.X - xw) < 1e-6 && Math.Abs(x.End.X - xw) < 1e-6;
        bool GableGirt(Member x, double yw) => Girt(x) && Math.Abs(x.Start.Y - yw) < 1e-6 && Math.Abs(x.End.Y - yw) < 1e-6;
        var members = m.Members.ToList();
        LoadCase Case(string name, LoadNature nature, Func<Member, (LoadDirection, double)?> f, bool sw = false)
        {
            var c = new LoadCase(name, sw) { Nature = nature };
            foreach (var x in members)
                if (f(x) is { } l)
                    c.Add(new MemberUniformLoad(x, l.Item1, l.Item2));
            m.AddLoadCase(c);
            return c;
        }
        Case("G", LoadNature.Permanent, x => Purlin(x) ? (LoadDirection.GlobalZ, -0.15 * spacing) : Girt(x) ? (LoadDirection.GlobalZ, -0.10 * 2) : null, sw: true);
        Case("Q", LoadNature.Variable, x => Purlin(x) ? (LoadDirection.GlobalZ, -0.25 * spacing) : null);
        Case("V0", LoadNature.Variable, x => Purlin(x) ? (LoadDirection.GlobalZ, 1.0 * q * spacing)
            : SideGirt(x, 0) ? (LoadDirection.GlobalX, 0.7 * q * 2) : SideGirt(x, span) ? (LoadDirection.GlobalX, 0.5 * q * 2) : null);
        Case("V90", LoadNature.Variable, x => Purlin(x) ? (LoadDirection.GlobalZ, 0.8 * q * spacing)
            : GableGirt(x, 0) ? (LoadDirection.GlobalY, 0.7 * q * 2) : GableGirt(x, length) ? (LoadDirection.GlobalY, 0.5 * q * 2)
            : SideGirt(x, 0) ? (LoadDirection.GlobalX, -0.7 * q * 2) : SideGirt(x, span) ? (LoadDirection.GlobalX, 0.7 * q * 2) : null);
        var d = ModelBridge.FromModel(m);
        int K(int i) => d.LoadCases[i].Key;
        d = PropertyEdits.AddCombination("ELU 01 — 1,25 G + 1,5 Q", [new(K(0), 1.25), new(K(1), 1.5)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 02 — 1,0 G + 1,4 V0", [new(K(0), 1.0), new(K(2), 1.4)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 03 — 1,0 G + 1,4 V90", [new(K(0), 1.0), new(K(3), 1.4)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 01 — G + Q", [new(K(0), 1.0), new(K(1), 1.0)]).Apply(d);
        return d;
    }

    [Fact]
    public void Galpao_gerado_fica_mais_leve_e_todas_as_barras_atendem()
    {
        var doc = Shed();
        var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), cancellationToken: TestContext.Current.CancellationToken);
        foreach (var g in r.Groups)
            output.WriteLine($"{g.Name}: {g.Before} -> {g.After}, {g.MassBefore:0} -> {g.MassAfter:0} kg, {g.Utilization:P0} {(g.Ok ? "" : "NÃO ATENDE")}");
        // Pode terminar num vai e volta entre dois arranjos (fica o mais pesado de cada grupo): vale a conferência abaixo.
        Assert.All(r.Groups, g => Assert.True(g.Ok, g.Name));

        var h = new DocumentHistory(doc);
        Assert.True(h.Execute(r.Edit));
        var after = h.Current;
        var forces = GroupOptimizer.Analyze(after)!;
        var model = ModelBridge.ToModel(after);
        var results = GroupOptimizer.Steel(model).Check(model, forces, after.Members.Keys.ToList(), TestContext.Current.CancellationToken);
        // Diagonal que nunca traciona (vento só em +X e +Y) sai sem esforços; as demais atendem.
        Assert.All(results, x => Assert.True(x.Status == CheckStatus.Ok || x.Notes.All(n => n.Id == "SEM_ESFORCOS"),
            $"{x.MemberId} {after.Members[x.MemberId].Section.Name}: {x.Status} {string.Join(" | ", x.Notes.Select(n => n.Id))}"));

        var mass = Catalogs.Quantities.Quantities.Of(after.Members.Values).Sum(l => l.Mass);
        var rate = mass / (20 * 12);
        output.WriteLine($"{mass:0} kg, {rate:0.0} kg/m²");
        Assert.InRange(rate, 12, 30);
    }
}
