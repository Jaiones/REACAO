using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Geradores de pórtico espacial e de grelha (roteiro 5.2d). Contagens pela conta fechada, com nx vãos em X, ny em Y e p
/// pavimentos: (nx + 1)(ny + 1)·p pilares, p·[nx(ny + 1) + ny(nx + 1)] vigas, (nx + 1)(ny + 1)(p + 1) nós e
/// (nx + 1)(ny + 1) apoios; a grelha tem as vigas de um nível, (nx + 1)(ny + 1) nós e 2(nx + ny) apoios no contorno.
/// </summary>
public sealed class SpaceFrameGeneratorTests
{
    private const string Profile = "W 150 x 13,0";

    private static int Count(ModelDocument d, MemberRole role) => d.Members.Values.Count(m => m.Design?.Role == role);

    [Fact]
    public void Portico_espacial_tem_as_contagens_da_conta_fechada_e_as_cotas_certas()
    {
        var d = Proposal.Create(ModelDocument.Empty(), "teste", "", [
            new SpaceFrameOp([5, 4], [6, 6, 6], [3.5, 3], Profile, Profile, "MR250", X: 1, Y: 2)]).Preview;
        int nx = 2, ny = 3, p = 2;

        Assert.Equal((nx + 1) * (ny + 1) * p, Count(d, MemberRole.Column));
        Assert.Equal(p * (nx * (ny + 1) + ny * (nx + 1)), Count(d, MemberRole.Beam));
        Assert.Equal((nx + 1) * (ny + 1) * (p + 1), d.Nodes.Count);
        Assert.Equal((nx + 1) * (ny + 1), d.Supports.Count);
        Assert.All(d.Supports.Keys, id => Assert.Equal(0, d.Nodes[id].Z));
        Assert.Equal([1.0, 6.0, 10.0], d.Nodes.Values.Select(n => n.X).Distinct().Order());
        Assert.Equal([2.0, 8.0, 14.0, 20.0], d.Nodes.Values.Select(n => n.Y).Distinct().Order());
        Assert.Equal([0.0, 3.5, 6.5], d.Nodes.Values.Select(n => Math.Round(n.Z, 9)).Distinct().Order());
    }

    [Fact]
    public void Grelha_tem_as_contagens_da_conta_fechada_e_apoio_so_no_contorno()
    {
        var d = Proposal.Create(ModelDocument.Empty(), "teste", "", [new GridOp([2, 2, 2], [3, 3], Profile, "MR250", Z: 4)]).Preview;
        int nx = 3, ny = 2;

        Assert.Equal(nx * (ny + 1) + ny * (nx + 1), Count(d, MemberRole.Beam));
        Assert.Equal((nx + 1) * (ny + 1), d.Nodes.Count);
        Assert.All(d.Nodes.Values, n => Assert.Equal(4, n.Z));
        Assert.Equal(2 * (nx + ny), d.Supports.Count);
        Assert.All(d.Supports.Values, s => Assert.Equal([true, true, true, false, false, false], s.Fixes));
        // Os nós de dentro (x = 2 ou 4 e y = 3) ficam livres.
        Assert.DoesNotContain(d.Supports.Keys, id => d.Nodes[id].Y == 3 && d.Nodes[id].X is 2 or 4);
    }

    [Fact]
    public void Recusa_vao_negativo_e_aplica_num_passo()
    {
        Assert.Throws<ProposalException>(() => Proposal.Create(ModelDocument.Empty(), "teste", "", [new GridOp([2, -1], [3], Profile, "MR250")]));

        var s = new DocumentSession();
        Assert.True(Proposal.Create(s.Document, "script", "pórtico", [new SpaceFrameOp([5], [5], [3], Profile, Profile, "MR250")]).Apply(s.History, [0]));
        Assert.Equal(4 + 4, s.Document.Members.Count);
        Assert.True(s.History.Undo());
        Assert.Empty(s.Document.Members);
    }

    // Teste de usuário novo (22/12): o prédio gerado já recebe o vento e a carga de piso pelos panos, sem desenhar pano a
    // pano. Contagem fechada: nx·ny·p panos de piso e cobertura e 2(nx + ny)·p de fachada; área de piso nx·ny vãos por
    // pavimento e a de fachada 2(Lx + Ly)·H.
    [Fact]
    public void Predio_com_panos_ja_recebe_o_vento_e_a_carga_de_piso()
    {
        var w = SampleModels.Frame().Members.First();
        double[] sx = [6, 6], sy = [5], h = [3, 3];
        var d = Reacao.Editor.Editing.GeneratorEdits.SpaceFrame(new Reacao.Editor.Scene.Vec3(0, 0, 0), sx, sy, h, w.Section, w.Section, w.Material,
            SupportType.Fixed, loadPanels: true).Apply(ModelDocument.Empty());
        int nx = 2, ny = 1, p = 2;
        Assert.Equal(nx * ny * p + 2 * (nx + ny) * p, d.LoadPanels.Count);
        var horizontal = d.LoadPanels.Values.Where(x => x.Outline.All(v => v.Z == x.Outline[0].Z)).ToList();
        Assert.Equal(nx * ny * p, horizontal.Count);
        Assert.Equal(12 * 5 * p, horizontal.Sum(x => Area(x.Outline)), 6);
        Assert.Equal(2 * (12 + 5) * 6, d.LoadPanels.Values.Except(horizontal).Sum(x => Area(x.Outline)), 6);

        // O vento só no envelope: cobertura e fachadas; o piso do meio não recebe pressão.
        var floor = horizontal.Where(x => x.Outline[0].Z < 6).Select(x => x.Id).ToHashSet();
        Assert.Equal(nx * ny, floor.Count);
        Assert.Equal(d.LoadPanels.Keys.Where(k => !floor.Contains(k)).Order(), Reacao.Editor.Editing.WindEdits.EnvelopePanels(d)!.Order());
        // Sem V0 o gerador não grava vento: o arquivo abre de novo (antes dava "V0 precisa ser maior que zero").
        Assert.Null(d.Wind);
        Reacao.Core.IO.ModelFile.FromJson(Reacao.Core.IO.ModelFile.ToJson(ModelBridge.ToModel(d)), out _);
        var model = ModelBridge.ToModel(d with
        {
            Wind = new WindSettings { V0 = 30, Cpi = [0.2, -0.3], S3Group = 3, Panels = Reacao.Editor.Editing.WindEdits.EnvelopePanels(d) },
        });
        var cases = Reacao.Codes.Wind.WindCaseGenerator.Generate(model).Cases;
        Assert.NotEmpty(cases);
        Assert.All(cases, c => Assert.DoesNotContain(c.Case.PanelLoads, l => floor.Contains(l.Panel)));
    }

    private static double Area(IReadOnlyList<Vector3> o)
    {
        var n = new Reacao.Editor.Scene.Vec3(0, 0, 0);
        for (var i = 0; i < o.Count; i++)
            n += Reacao.Editor.Scene.Vec3.Cross(new(o[i].X, o[i].Y, o[i].Z), new(o[(i + 1) % o.Count].X, o[(i + 1) % o.Count].Y, o[(i + 1) % o.Count].Z));
        return n.Length / 2;
    }
}
