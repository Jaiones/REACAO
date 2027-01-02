using Avalonia.Headless.XUnit;
using Reacao.App.Modules.Concreto;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Superleste, pilar 1 (02/01/2027): a prumada dizia "atende" no lance que a verificação da barra (faixa, Status e memorial)
// reprovava pela passagem do lance de cima, maior, para ele (NBR 6118 17.2.5 e 21.2). Lance de 30 × 30 sob um de 30 × 45
// com 1.400 kN: as esperas do de cima (pouca armadura) não bastam na seção comum de 30 × 30, embora o de baixo, com a dele, atenda.
public sealed class ConcreteStackBarCheckTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    internal static StructuralModel Model()
    {
        var m = new StructuralModel();
        var c25 = Concrete.FromFck(25).ToCoreMaterial();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddNode(3, 0, 0, 6);
        m.AddNode(4, 4, 0, 3);
        m.AddNode(5, 4, 0, 6);
        m.AddNode(6, 0, 4, 3);
        m.AddNode(7, 0, 4, 6);
        var low = new RectangleSection(0.30, 0.30).ToCoreSection() with { Name = "Ret 30x30" };
        var high = new RectangleSection(0.30, 0.45).ToCoreSection() with { Name = "Ret 30x45" };
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), low, c25) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), high, c25) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddMember(new Member(3, m.GetNode(2), m.GetNode(4), new RectangleSection(0.20, 0.50).ToCoreSection(), c25) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(4, m.GetNode(3), m.GetNode(5), new RectangleSection(0.20, 0.50).ToCoreSection(), c25) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(5, m.GetNode(2), m.GetNode(6), new RectangleSection(0.20, 0.50).ToCoreSection(), c25) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(6, m.GetNode(3), m.GetNode(7), new RectangleSection(0.20, 0.50).ToCoreSection(), c25) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddSupport(new Support(m.GetNode(6), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(7), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(4), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(5), [true, true, true, true, true, true]));
        var g = new LoadCase("G");
        g.Add(new NodalLoad(m.GetNode(3), Fz: -1000));
        m.AddLoadCase(g);
        m.AddCombination("ELU", (g, 1.4));
        return m;
    }

    [Fact]
    public void Titulo_lista_as_secoes_que_mudam()
    {
        var m = Model();
        Assert.Equal("Ret 30x30 → Ret 30x45", ConcreteModuleViewModel.Sections(m, [1, 2]));
        Assert.Equal("Ret 30x30", ConcreteModuleViewModel.Sections(m, [1]));
    }

    [AvaloniaFact]
    public void Lance_reprovado_na_barra_reprova_na_prumada()
    {
        _s.Vm.Session.OpenJson(ModelFile.ToJson(Model()));
        _s.Vm.RunAnalysisNow();
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        var bar = new ConcreteMemberDesigner().Check(model, new Reacao.Editor.Results.ResultDesignForces(_s.Vm.LastResults!), [1]).Single();
        _s.Vm.OpenConcreteElement(1);
        var vm = _s.Vm.ConcreteModule!;
        vm.OpenStackCommand.Execute(null);

        var lift = vm.StackRows.Last(r => r.Title.StartsWith("Lance 1", StringComparison.Ordinal));
        Assert.True(bar.Status == CheckStatus.Fails, string.Join(" / ", bar.Notes.Select(n => n.Message)) + " :: " + string.Join(" / ", bar.Checks.Select(c => $"{c.Title} {c.Utilization:0.00}"))); // o caso precisa reprovar na barra para o teste valer
        Assert.False(lift.Ok);
        Assert.All(bar.Checks.Where(c => !c.Ok), c => Assert.Contains(c.Title, lift.Failures, StringComparison.Ordinal));
        Assert.False(vm.StackOk);
    }
}
