using Avalonia.Headless.XUnit;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Prumada com lance que a NBR 6118 não deixa verificar (λ > 200, 15.8.1): a linha dizia só "não tem verificação de
// flexo-compressão" e o cabeçalho ficava vazio (Superleste, pilares 109 a 111, 01/01/2027). Agora vêm o motivo e a contagem.
public sealed class ConcreteStackReasonTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Cantilever()
    {
        // Pilar 20 × 20 de 12 m em balanço: ℓe = 24 m, i = 0,2/√12 = 5,8 cm, λ ≈ 416.
        var m = new StructuralModel();
        var c25 = Concrete.FromFck(25).ToCoreMaterial();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 12);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(0.20, 0.20).ToCoreSection(), c25)
            { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        var g = new LoadCase("G");
        g.Add(new NodalLoad(m.GetNode(2), Fz: -20));
        m.AddLoadCase(g);
        m.AddCombination("ELU", (g, 1.4));

        return ModelFile.ToJson(m);
    }

    [AvaloniaFact]
    public void Lance_sem_verificacao_diz_o_motivo()
    {
        _s.Vm.Session.OpenJson(Cantilever());
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteElement(1);
        var vm = _s.Vm.ConcreteModule!;
        vm.OpenStackCommand.Execute(null);

        var row = Assert.Single(vm.StackRows);
        Assert.False(row.Ok);
        Assert.Contains("λ > 200", row.Failures, StringComparison.Ordinal);
        Assert.False(vm.StackOk);
        Assert.Equal("1 lance não atende.", vm.StackText);
        Assert.Contains("λ > 200", vm.ElementMessage, StringComparison.Ordinal); // a vista por lance diz o mesmo
    }

    // A fundação entra com a verificação dela: antes a linha só tinha as esperas e nunca reprovava. Sapata de 0,6 × 0,6 m
    // com 429 kN de serviço: 429/0,36 ≈ 1 190 kPa contra 300 de tensão admissível.
    [AvaloniaFact]
    public void Fundacao_da_prumada_mostra_a_verificacao()
    {
        var m = new StructuralModel();
        var c25 = Concrete.FromFck(25).ToCoreMaterial();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(0.30, 0.30).ToCoreSection(), c25)
            { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(2), [true, true, false, false, false, false]));
        var g = new LoadCase("G");
        g.Add(new NodalLoad(m.GetNode(2), Fz: -600 / 1.4));
        m.AddLoadCase(g);
        m.AddCombination("ELU", (g, 1.4));
        m.AddCombination(new LoadCombination("ELS", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.Foundations = [new Foundation(5, FoundationKind.Footing, [new FoundationColumn(1, 0.30, 0.30)], 0.6, 0.6, 0.3, 0.04, 25_000) { SoilPressure = 300 }];

        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteElement(1);
        var vm = _s.Vm.ConcreteModule!;
        vm.OpenStackCommand.Execute(null);

        var foundation = vm.StackRows.Single(r => !r.IsLift);
        Assert.False(foundation.Ok);
        Assert.True(foundation.HasFailures);
        Assert.True(foundation.HasPlainResistance, foundation.ResistanceText);
        Assert.False(vm.StackOk);
        Assert.StartsWith("A fundação não atende. O lance usa ", vm.StackText, StringComparison.Ordinal);
    }

    // Com a janela, a prumada abre na hora com aviso e o detalhamento chega depois (pilares de 10 s na casa Beach Life).
    [AvaloniaFact]
    public void Prumada_detalha_fora_da_tela()
    {
        _s.Vm.Session.OpenJson(Cantilever());
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteElement(1);
        var vm = _s.Vm.ConcreteModule!;
        var pending = new List<(Action Work, Action Then)>();
        vm.RunInBackground = (work, then) => pending.Add((work, then));
        vm.OpenStackCommand.Execute(null);

        Assert.Empty(vm.StackRows);
        Assert.Equal("Detalhando a prumada…", vm.StackText);
        var (work, then) = pending.Last();
        work();
        then();
        Assert.Single(vm.StackRows);
        Assert.Equal("1 lance não atende.", vm.StackText);
    }
}
