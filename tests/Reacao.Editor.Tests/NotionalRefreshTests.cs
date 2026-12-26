using System.Collections.Immutable;
using Xunit;
using Reacao.Codes.Imperfections;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;

namespace Reacao.Editor.Tests;

/// <summary>
/// Casos de imperfeição global refeitos na hora do cálculo: a força nocional é a carga vertical do caso de origem vezes a
/// inclinação (NBR 8800:2024, 4.10.7.1.1: h/333 ou 0,3 % da gravidade), com os perfis e as cargas do momento, e conta também
/// as cargas dos panos. Conferência por equilíbrio: a soma das reações horizontais do caso de imperfeição é a inclinação vezes
/// a soma das reações verticais do caso de origem.
/// </summary>
public class NotionalRefreshTests
{
    [Fact]
    public void Imperfection_case_follows_current_profiles_and_panel_loads()
    {
        var model = new StructuralModel();
        var steel = new Material("ASTM A572 Gr. 50", 2e8, 77, 7.7e7, 1.2e-5) { Kind = MaterialKind.Steel };
        var beam = new Section("Viga", 5e-3, 5e-5, 5e-6, 1e-7);
        var column = new Section("Pilar", 8e-3, 8e-5, 2e-5, 2e-7);
        Node[] low = [.. new[] { (0, 0), (5, 0), (5, 4), (0, 4) }.Select((p, i) => model.AddNode(i + 1, p.Item1, p.Item2, 0))];
        Node[] top = [.. new[] { (0, 0), (5, 0), (5, 4), (0, 4) }.Select((p, i) => model.AddNode(i + 5, p.Item1, p.Item2, 3))];
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, low[i], top[i], column, steel));
            model.AddMember(new Member(i + 5, top[i], top[(i + 1) % 4], beam, steel));
            model.AddSupport(Support.Fixed(low[i]));
        }

        model.SetLoadPanel(new LoadPanel(1, [new(0, 0, 3), new(5, 0, 3), new(5, 4, 3), new(0, 4, 3)]));
        var g = model.AddLoadCase(new LoadCase("G", true) { Nature = LoadNature.Permanent });
        var q = model.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable });
        q.Add(new MemberPointLoad(model.GetMember(5), LoadDirection.GlobalZ, -8, 2));
        const double angle = 1.0 / 333;
        NotionalLoads.Create(model, g, angle, LoadDirection.GlobalX);
        NotionalLoads.Create(model, q, angle, LoadDirection.GlobalY);
        var doc = ModelBridge.FromModel(model);

        // Depois de criados: pilar trocado por um mais pesado (troca pelo mais leve) e sobrecarga de 2 kN/m² no pano.
        var heavy = new Section("Pilar pesado", 2e-2, 8e-5, 2e-5, 2e-7);
        doc = doc with { Members = doc.Members.SetItems(doc.Members.Values.Where(m => m.Id <= 4).Select(m => KeyValuePair.Create(m.Id, m.With(section: heavy)))) };
        var qKey = doc.LoadCases.Single(c => c.Name == "Q").Key;
        doc = doc with { LoadCases = doc.LoadCases.Select(c => c.Key == qKey ? c with { Loads = c.Loads.Add(new PanelLoad(1, -2)) } : c).ToImmutableList() };

        var set = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(set.Messages, m => m.Severity == MessageSeverity.Error);
        IResultState State(string name) => set.States.Single(s => s.Name == name).State!;
        double Sum(string name, Func<SupportReaction, double> f) => Enumerable.Range(1, 4).Sum(n => f(State(name).Reaction(n)));

        // G: peso próprio com o pilar novo (4 × 3 m × 2e-2 × 77 + vigas). Q: 8 kN + 2 kN/m² × 20 m² = 48 kN.
        Assert.Equal(48, Sum("Q", r => r.Fz), 6);
        Assert.Equal(angle * Sum("G", r => r.Fz), -Sum(doc.LoadCases.Single(c => c.Imperfection?.SourceKey == doc.LoadCases.Single(x => x.Name == "G").Key).Name, r => r.Fx), 6);
        Assert.Equal(angle * Sum("Q", r => r.Fz), -Sum(doc.LoadCases.Single(c => c.Imperfection?.SourceKey == qKey).Name, r => r.Fy), 6);
    }
}
