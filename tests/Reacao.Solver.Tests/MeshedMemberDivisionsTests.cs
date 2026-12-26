using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Solver.Tests;

public class MeshedMemberDivisionsTests
{
    /// <summary>
    /// A viga que a malha da laje já partiu em 10 trechos não é partida de novo por "2 divisões"; o pilar, sem malha, é.
    /// Na análise linear a barra é exata com qualquer número de trechos, então a carga nas reações não muda.
    /// </summary>
    [Fact]
    public void Trecho_ja_partido_pela_malha_nao_se_divide_de_novo()
    {
        var concrete = new Material("C30", 27e6, 25, 27e6 / 2.4);
        var section = new Section("Ret 20x50", 0.1, 0.5 * 0.008 / 12, 0.2 * 0.125 / 12, 1e-3);
        var model = new StructuralModel();
        var corners = new[] { (0.0, 0.0), (4.0, 0.0), (4.0, 4.0), (0.0, 4.0) };
        var tops = new List<Node>();
        foreach (var (x, y) in corners)
        {
            var id = tops.Count + 1;
            var foot = model.AddNode(id, x, y, 0);
            tops.Add(model.AddNode(id + 4, x, y, 3));
            model.AddSupport(Support.Fixed(foot));
            model.AddMember(new Member(id, foot, tops[^1], section, concrete));
        }

        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(5 + i, tops[i], tops[(i + 1) % 4], section, concrete));
        }

        model.SetPlate(new Plate(1, tops.Select(n => new Vector3(n.X, n.Y, n.Z)).ToArray(), 0.12, concrete, 0.5));
        model.AddLoadCase(new LoadCase("q").Add(new PlatePressure(1, -5, ShellLoadDirection.GlobalZ)));
        model.Analysis = model.Analysis with { MemberDivisions = 2 };

        var analysis = AnalysisModel.Build(model);

        Assert.All(Enumerable.Range(1, 4), id => Assert.Equal(2, analysis.MemberPieces[id].Count));
        // 8 trechos de 0,5 m mais as linhas da malha a 12,5 cm de cada pilar (SlabBeamShearMeshTests).
        Assert.All(Enumerable.Range(5, 4), id => Assert.Equal(10, analysis.MemberPieces[id].Count));
        var result = LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]);
        Assert.Equal(5 * 16, analysis.Model.Supports.Sum(s => result.Reaction(s.Node.Id).Fz), 1e-6);
    }

    /// <summary>
    /// Viga da borda alguns micrômetros fora do contorno da laje (arredondamento de coordenadas vindas do IFC): a ponta
    /// em (4; 4·10⁻⁶) deixa os nós da malha na borda até 4 µm do eixo. Todos se ligam à viga, com a mesma folga relativa
    /// do aviso NO_SOBRE_BARRA (10⁻⁶ do comprimento); antes, com 10⁻⁶ m fixo, só os do primeiro metro.
    /// </summary>
    [Fact]
    public void Viga_quase_no_contorno_se_liga_a_toda_a_borda()
    {
        var concrete = new Material("C30", 27e6, 25, 27e6 / 2.4);
        var section = new Section("Ret 20x50", 0.1, 0.5 * 0.008 / 12, 0.2 * 0.125 / 12, 1e-3);
        var model = new StructuralModel();
        var corners = new[] { (0.0, 0.0), (4.0, 4e-6), (4.0, 4.0), (0.0, 4.0) };
        var tops = new List<Node>();
        foreach (var (x, y) in corners)
        {
            var id = tops.Count + 1;
            var foot = model.AddNode(id, x, y, 0);
            tops.Add(model.AddNode(id + 4, x, y, 3));
            model.AddSupport(Support.Fixed(foot));
            model.AddMember(new Member(id, foot, tops[^1], section, concrete));
        }

        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(5 + i, tops[i], tops[(i + 1) % 4], section, concrete));
        }

        model.SetPlate(new Plate(1, new[] { new Vector3(0, 0, 3), new Vector3(4, 0, 3), new Vector3(4, 4, 3), new Vector3(0, 4, 3) }, 0.12, concrete, 0.5));
        var analysis = AnalysisModel.Build(model);
        // Nós da malha na borda y = 0 dentro da viga (sem as pontas): todos viram emendas dela.
        var inner = analysis.Model.Nodes.Where(n => Math.Abs(n.Y) < 1e-5 && Math.Abs(n.Z - 3) < 1e-9 && n.X > 1e-3 && n.X < 4 - 1e-3).ToList();
        var ends = analysis.MemberPieces[5].Select(p => analysis.Model.GetMember(p.MemberId)).SelectMany(m => new[] { m.Start.Id, m.End.Id }).ToHashSet();
        Assert.True(inner.Count >= 7);
        Assert.All(inner, n => Assert.Contains(n.Id, ends));
    }

    /// <summary>
    /// Laje com os cantos 0,05 mm fora dos nós das vigas (contorno do IFC do Duplex, coordenadas dos nós arredondadas a
    /// 0,1 mm): o canto passa para o nó. Antes, a malha punha um nó ao lado do da viga e a viga era dividida num trecho de
    /// 0,05 mm, que dava mecanismo falso pela diferença de rigidez.
    /// </summary>
    [Fact]
    public void Canto_da_laje_a_decimos_de_milimetro_vai_para_o_no_da_viga()
    {
        var concrete = new Material("C30", 27e6, 25, 27e6 / 2.4);
        var section = new Section("Ret 20x50", 0.1, 0.5 * 0.008 / 12, 0.2 * 0.125 / 12, 1e-3);
        var model = new StructuralModel();
        var corners = new[] { (0.0, 0.0), (4.0, 0.0), (4.0, 4.0), (0.0, 4.0) };
        var tops = new List<Node>();
        foreach (var (x, y) in corners)
        {
            var id = tops.Count + 1;
            var foot = model.AddNode(id, x, y, 0);
            tops.Add(model.AddNode(id + 4, x, y, 3));
            model.AddSupport(Support.Fixed(foot));
            model.AddMember(new Member(id, foot, tops[^1], section, concrete));
        }

        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(5 + i, tops[i], tops[(i + 1) % 4], section, concrete));
        }

        const double off = 5e-5;
        model.SetPlate(new Plate(1, new[] { new Vector3(off, -off, 3), new Vector3(4 - off, off, 3), new Vector3(4, 4 + off, 3), new Vector3(-off, 4, 3) }, 0.12, concrete, 0.5));
        var analysis = AnalysisModel.Build(model);
        Assert.DoesNotContain(analysis.Model.Members, m => m.Length < 1e-3);
        Assert.All(analysis.Model.Shells.SelectMany(s => s.Nodes).Distinct(), n => Assert.DoesNotContain(tops, t => t.Id != n.Id && Math.Abs(t.X - n.X) + Math.Abs(t.Y - n.Y) + Math.Abs(t.Z - n.Z) < 1e-3));
        var lc = new LoadCase("q");
        lc.Add(new NodalLoad(analysis.Model.GetNode(tops[2].Id), Fz: -10));
        Reacao.Solver.LinearStaticAnalysis.Run(analysis.Model, lc);
    }
}
