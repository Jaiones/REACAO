using Reacao.Editor.Assistant;
using Reacao.Editor.Scene;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Pedido do João (27/12): "lance 2 pilares e uma viga pela face" saía sempre de eixo a eixo. A viga agora aceita a face
/// dos pilares (desenho deslocado de meia largura do pilar menos meia largura da viga) e o sólido na tela vai de face a
/// face dos pilares. O cálculo continua pelo eixo dos nós. Geometria conferida à mão: pilar 20 × 50 com a maior medida
/// em y, viga 15 × 40.
/// </summary>
public sealed class BeamFaceTests
{
    private const string Columns = """
        {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":0,"yf":0,"zf":3,"secao":"Ret 20x50","material":"C30","funcao":"pilar","rotacao":90},
        {"tipo":"acrescentar_barra","xi":5,"yi":0,"zi":0,"xf":5,"yf":0,"zf":3,"secao":"Ret 20x50","material":"C30","funcao":"pilar","rotacao":90}
        """;

    private static DocumentSession With(string beam)
    {
        var s = new DocumentSession();
        Approve(s, "[" + Columns + "," + beam + "]");
        return s;
    }

    private static SceneMember Beam(DocumentSession s) =>
        SceneModel.Build(s.Document).Members.Single(m => Math.Abs(m.Start.Z - 3) < 1e-9 && Math.Abs(m.End.Z - 3) < 1e-9);

    [Fact]
    public void Viga_pelo_eixo_aparece_de_face_a_face_dos_pilares()
    {
        var m = Beam(With("""{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":5,"yf":0,"zf":3,"secao":"Ret 15x40","material":"C30","funcao":"viga"}"""));
        // Linha no eixo; sólido de 0,10 a 4,90 (meia medida do pilar na direção da viga).
        Assert.Equal(0, m.Start.X, 9);
        Assert.Equal(5, m.End.X, 9);
        Assert.Equal(0.10, m.SolidStart!.Value.X, 6);
        Assert.Equal(4.90, m.SolidEnd!.Value.X, 6);
        Assert.Equal(0, m.SolidStart.Value.Y, 6);
    }

    [Theory]
    [InlineData("esquerda", 0.175)]
    [InlineData("direita", -0.175)]
    [InlineData("+y", 0.175)]
    [InlineData("-y", -0.175)]
    public void Viga_alinhada_a_face_do_pilar(string face, double y)
    {
        var s = With($$"""{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":5,"yf":0,"zf":3,"secao":"Ret 15x40","material":"C30","funcao":"viga","face":"{{face}}"}""");
        var m = Beam(s);
        // 0,25 (meio pilar em y) − 0,075 (meia viga) = 0,175; nós e cálculo no eixo.
        Assert.Equal(0, m.Start.Y, 9);
        Assert.Equal(y, m.SolidStart!.Value.Y, 6);
        Assert.Equal(y, m.SolidEnd!.Value.Y, 6);
        Assert.Equal(0.10, m.SolidStart.Value.X, 6);
        var beam = s.Document.Members.Values.Single(b => b.Section.Name.Contains("15", StringComparison.Ordinal));
        Assert.Equal(y, beam.Placement!.GlobalOffsetAtStart.Y, 6);
        Assert.False(beam.Placement.AffectsAnalysis);
    }

    [Theory]
    [InlineData("""{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":5,"yf":0,"zf":3,"secao":"Ret 15x40","material":"C30","face":"+x"}""", "paralela")]
    [InlineData("""{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":5,"yf":0,"zf":3,"secao":"Ret 15x40","material":"C30","face":"cima"}""", "esquerda ou direita")]
    [InlineData("""{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":5,"yf":0,"zf":3,"secao":"Ret 60x40","material":"C30","face":"esquerda"}""", "mais larga que o pilar")]
    [InlineData("""{"tipo":"acrescentar_barra","xi":0,"yi":3,"zi":3,"xf":5,"yf":3,"zf":3,"secao":"Ret 15x40","material":"C30","face":"esquerda"}""", "lance os pilares antes")]
    [InlineData("""{"tipo":"acrescentar_barra","xi":2,"yi":0,"zi":0,"xf":2,"yf":0,"zf":3,"secao":"Ret 15x40","material":"C30","face":"esquerda"}""", "viga horizontal")]
    public void Face_impossivel_recusa_e_diz_por_que(string beam, string expected)
    {
        var s = new DocumentSession();
        Approve(s, "[" + Columns + "]");
        var e = Assert.ThrowsAny<Exception>(() => Proposal.Create(s.Document, "teste", "viga pela face", ProposalTools.Read("[" + beam + "]")));
        Assert.Contains(expected, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pilar_com_vigas_por_varias_direcoes_e_topo_na_laje()
    {
        // Caso da imagem do João (27/12): vigas chegando ao mesmo pilar por x e por y, com o topo na cota da laje.
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":0,"yf":0,"zf":3,"secao":"Ret 20x50","material":"C30","funcao":"pilar","rotacao":90},
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":4,"yf":0,"zf":3,"secao":"Ret 15x40","material":"C30","funcao":"viga","insercao":"topo"},
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":-4,"yf":0,"zf":3,"secao":"Ret 15x40","material":"C30","funcao":"viga","insercao":"topo"},
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":0,"yf":4,"zf":3,"secao":"Ret 15x40","material":"C30","funcao":"viga","insercao":"topo"}]
            """);
        var beams = SceneModel.Build(s.Document).Members.Where(m => Math.Abs(m.Start.Z - 3) < 1e-9 && Math.Abs(m.End.Z - 3) < 1e-9).ToList();
        Assert.Equal(3, beams.Count);
        foreach (var m in beams)
        {
            var atColumn = m.Start.X == 0 && m.Start.Y == 0 ? m.SolidStart!.Value : m.SolidEnd!.Value;
            var far = m.Start.X == 0 && m.Start.Y == 0 ? m.SolidEnd!.Value : m.SolidStart!.Value;
            // Face do pilar: 0,10 em x, 0,25 em y; a ponta sem pilar fica no nó.
            var alongY = Math.Abs(m.End.Y - m.Start.Y) > 1;
            Assert.Equal(alongY ? 0.25 : 0.10, Math.Abs(alongY ? atColumn.Y : atColumn.X), 6);
            Assert.Equal(4, Math.Abs(alongY ? far.Y : far.X), 6);
            // Topo da viga no plano dos nós: o eixo do sólido desce meia altura.
            Assert.Equal(2.80, atColumn.Z, 6);
        }
    }
}
