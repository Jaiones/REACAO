using Avalonia.Headless.XUnit;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Túnel virtual usado pela primeira vez (Superleste, 02/01/2027): sem panos nem vento, "Rodar" respondia "OpenFOAM não
// encontrado" em vez de dizer o que falta no projeto, e o erro ficava na tela ao abrir outro arquivo.
public sealed class OpenFoamFirstUseTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Bare()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(0.20, 0.20).ToCoreSection(), Concrete.FromFck(25).ToCoreMaterial()));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        return ModelFile.ToJson(m);
    }

    [AvaloniaFact]
    public async Task Projeto_sem_panos_diz_o_que_falta_antes_de_procurar_o_OpenFOAM()
    {
        _s.Vm.Session.OpenJson(Bare());
        _s.Vm.OpenOpenFoam();
        var o = _s.Vm.OpenFoam!;
        Assert.False(o.IsReady);

        await o.RunCommand.ExecuteAsync(null);

        Assert.Equal(_s.L["openfoam.error.notReady"], o.Error);
        Assert.Null(o.Installation); // nem procurou

        _s.Vm.Session.OpenJson(OpenFoamFlowScreenTests.ShedWithWind());
        _s.Vm.OpenOpenFoam();
        Assert.True(o.IsReady);
        Assert.Equal("", o.Error); // o erro do outro arquivo não fica
    }
}
