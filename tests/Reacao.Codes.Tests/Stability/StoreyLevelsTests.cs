using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Stability;

public class StoreyLevelsTests
{
    /// <summary>
    /// Galpão IBLab: níveis escolhidos no topo do pilar (5,5 m) e na cumeeira da treliça (6 m). A 0,5 m um do outro, são um
    /// pavimento só, na cota de cima, como as cotas tiradas das barras (o B_2 de C.2.3 é do andar dos pilares).
    /// </summary>
    [Fact]
    public void Niveis_escolhidos_a_menos_de_1_5_m_sao_um_pavimento()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 0, 0, 5.5);
        var c = model.AddNode(3, 0, 0, 6);
        model.AddSupport(new Support(a, [true, true, true, true, true, true]));
        var section = new Section("W", 0.003, 3e-5, 3e-6, 1e-7);
        var steel = new Material("aço", 200e6, 78.5, 77e6);
        model.AddMember(new Member(1, a, b, section, steel));
        model.AddMember(new Member(2, b, c, section, steel));
        model.AddLevel(new Level("Topo do pilar", 5.5));
        model.AddLevel(new Level("Cumeeira", 6));
        Assert.Equal([6.0], StoreyLevels.Of(model).Levels);

        model.AddNode(4, 0, 0, 9);
        model.AddMember(new Member(3, c, model.Nodes.First(n => n.Id == 4), section, steel));
        model.AddLevel(new Level("Outro", 9));
        Assert.Equal([6.0, 9.0], StoreyLevels.Of(model).Levels);
    }
}
