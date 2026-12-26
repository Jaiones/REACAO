using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// A mensagem de mecanismo diz a causa provável pelo modo sem rigidez (K·x = 0; Bathe, Finite Element Procedures,
/// 2ª ed., seção 11.2.1, autovalor zero = corpo rígido). Casos fechados: cada modelo tem um só movimento livre,
/// conhecido de antemão.
/// </summary>
public class MechanismCauseTests
{
    private static MechanismException Fail(StructuralModel model, Node loaded) =>
        Assert.Throws<MechanismException>(() => LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(loaded, Fz: -1))));

    [Fact]
    public void Viga_sobre_rolos_desliza_inteira_em_X()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 5, 0);
        var c = model.AddPlaneNode(3, 10, 0);
        model.AddMember(Frame(1, a, b));
        model.AddMember(Frame(2, b, c));
        model.AddSupport(Support.RollerZ(a));
        model.AddSupport(Support.RollerZ(c));

        var error = Fail(model, b);
        Assert.Contains("estrutura inteira se desloca em X", error.Message);
        Assert.Equal(error.Cause, error.GetDiagnostic()["causa"]);
    }

    [Fact]
    public void Viga_espacial_so_com_rotulas_gira_inteira_em_torno_do_eixo()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 6, 0, 0);
        model.AddMember(Frame3(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.Pinned(b));

        var error = Fail(model, b);
        Assert.Contains("estrutura inteira gira em torno de X", error.Message);
    }

    [Fact]
    public void No_preso_so_por_barra_de_trelica_alinhada_cai_sozinho()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 4, 0);
        var c = model.AddPlaneNode(3, 4, 3);
        var d = model.AddPlaneNode(4, 8, 3);
        model.AddMember(Truss(1, a, b));
        model.AddMember(Frame(2, c, d));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.Fixed(c));

        var error = Fail(model, b);
        Assert.Contains("Só o nó 2 se desloca em Z", error.Message);
    }

    [Fact]
    public void Portico_rotulado_tem_parte_sem_travamento()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 3);
        var c = model.AddPlaneNode(3, 5, 3);
        var d = model.AddPlaneNode(4, 5, 0);
        model.AddMember(Frame(1, a, b));
        model.AddMember(Frame(2, b, c, releaseI: true, releaseJ: true));
        model.AddMember(Frame(3, c, d));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.Pinned(d));

        var error = Fail(model, b);
        Assert.Contains("Uma parte do modelo", error.Message);
        Assert.Contains("falta travamento ou contraventamento", error.Message);
    }
}
