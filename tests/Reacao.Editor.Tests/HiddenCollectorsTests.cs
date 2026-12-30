using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

public sealed class HiddenCollectorsTests
{
    /// <summary>
    /// Pórtico plano de dois vãos com X de um lado e o vento no nó oposto. Com o diafragma rígido, a normal das vigas da
    /// linha do contraventamento é nula e o aviso as cita; sem ele, a viga leva a força até a diagonal e não há aviso. A
    /// viga perpendicular, fora da linha, nunca é citada.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Diafragma_rigido_esconde_a_forca_da_viga_que_alimenta_o_contraventamento(bool diaphragm)
    {
        var model = new StructuralModel();
        var steel = new Material("Aço", 200e6, 0.3, 78.5);
        var section = new Section("S", 0.006, 1e-4, 1e-4, 1e-6);
        Node N(int id, double x, double y, double z) => model.AddNode(id, x, y, z);
        Node[] top = [N(1, 0, 0, 3), N(2, 6, 0, 3), N(3, 12, 0, 3), N(4, 0, 5, 3)];
        Node[] foot = [N(5, 0, 0, 0), N(6, 6, 0, 0), N(7, 12, 0, 0), N(8, 0, 5, 0)];
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, foot[i], top[i], section, steel));
            model.AddSupport(Support.Fixed(foot[i]));
        }

        model.AddMember(new Member(5, top[0], top[1], section, steel));
        model.AddMember(new Member(6, top[1], top[2], section, steel));
        model.AddMember(new Member(7, top[0], top[3], section, steel));
        model.AddMember(new Member(8, foot[0], top[1], section, steel, behavior: MemberBehavior.Truss));
        if (diaphragm)
            model.AddDiaphragm("Piso 1", top);
        var wind = new LoadCase("V", false);
        wind.Add(new NodalLoad(top[2], Fx: -100));
        model.AddLoadCase(wind);

        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        var warning = set.Messages.Where(m => m.Code == "COLETOR_NO_DIAFRAGMA").ToList();
        var n = Math.Abs(set.States[0].State!.InternalForcesAt(6, 0).N);
        if (diaphragm)
        {
            Assert.Equal([5, 6], Assert.Single(warning).Entities.Select(e => e.Number));
            Assert.True(n < 1e-3, $"{n}");
        }
        else
        {
            Assert.Empty(warning);
            Assert.True(n > 50, $"{n}");
        }
    }
}
