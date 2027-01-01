using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Gerador de galpão (roteiro 5.2b). Contagens pela conta fechada, com f = m + 1 pórticos (m módulos) e n trechos por
/// água: f·(2n + 3) nós; 2f pilares; 2n·f vigas; (2n + 1)·m terças; nos módulos das pontas (mín(m, 2)), 4n tirantes na
/// cobertura e 4 nas paredes; 2f apoios.
/// </summary>
public sealed class ShedGeneratorTests
{
    private const string Profile = "W 150 x 13,0";

    private static ShedOp Shed(int bays = 3, string apoio = "engaste") =>
        new(20, Enumerable.Repeat(6.0, bays).ToList(), 6, 8, 2, Profile, Profile, Profile, Profile, "MR250", apoio, X: 1, Y: 2);

    private static int Count(ModelDocument d, MemberRole role) => d.Members.Values.Count(m => m.Design?.Role == role);

    [Theory]
    [InlineData(3, 2)]
    [InlineData(1, 1)]
    public void Galpao_tem_as_contagens_da_conta_fechada(int bays, int ends)
    {
        var d = Proposal.Create(ModelDocument.Empty(), "teste", "", [Shed(bays)]).Preview;
        int f = bays + 1, n = 2;
        // Pórticos com pé de X (os dos módulos das pontas): os dois pilares se dividem 5 cm acima da base.
        var braced = Math.Min(f, 4);

        Assert.Equal(f * (2 * n + 3) + 2 * braced, d.Nodes.Count);
        Assert.Equal(2 * f + 2 * braced, Count(d, MemberRole.Column));
        Assert.Equal(2 * n * f, Count(d, MemberRole.Beam));
        Assert.Equal((2 * n + 1) * bays, Count(d, MemberRole.Purlin));
        Assert.Equal(ends * (4 * n + 4), Count(d, MemberRole.Tie));
        Assert.Equal(2 * f, d.Supports.Count);
        Assert.All(d.Supports.Keys, id => Assert.Equal(0, d.Nodes[id].Z));
    }

    [Fact]
    public void Galpao_tem_cumeeira_no_meio_do_vao_e_tirantes_so_de_tracao()
    {
        var d = Proposal.Create(ModelDocument.Empty(), "teste", "", [Shed()]).Preview;

        var top = d.Nodes.Values.Where(n => n.Z == d.Nodes.Values.Max(m => m.Z)).ToList();
        Assert.Equal(4, top.Count);
        Assert.All(top, n => Assert.Equal(8, n.Z, 9));
        Assert.All(top, n => Assert.Equal(1 + 10, n.X, 9));
        Assert.Equal([2.0, 8.0, 14.0, 20.0], top.Select(n => Math.Round(n.Y, 9)).Order());
        Assert.All(d.Members.Values.Where(m => m.Design?.Role == MemberRole.Tie),
            m => Assert.Equal(MemberKinds.Of(MemberKind.Bracing).Axial, m.AxialLimit));
        // Terça da metade da água: z = 6 + (8 − 6)/2 = 7 m, em x = 1 + 5 m.
        Assert.Contains(d.Nodes.Values, n => Math.Abs(n.X - 6) < 1e-9 && Math.Abs(n.Z - 7) < 1e-9);
    }

    [Fact]
    public void Galpao_recusa_cumeeira_abaixo_do_pilar_e_aplica_num_passo()
    {
        var bad = new ShedOp(20, [6], 6, 5, 2, Profile, Profile, Profile, Profile, "MR250");
        Assert.Throws<ProposalException>(() => Proposal.Create(ModelDocument.Empty(), "teste", "", [bad]));

        var s = new DocumentSession();
        Assert.True(Proposal.Create(s.Document, "script", "galpão", [Shed()]).Apply(s.History, [0]));
        Assert.NotEmpty(s.Document.Members);
        Assert.True(s.History.Undo());
        Assert.Empty(s.Document.Members);
    }

    // Galpão de uma água pelo assistente (limitação do Catálogo: a proposta não tinha a opção da tela): uma nave, beiral
    // alto à direita na altura da cumeeira, como GeneratorEdits.ShedLines com monoSlope.
    [Fact]
    public void Galpao_de_uma_agua_pelo_assistente_sai_igual_ao_da_tela()
    {
        var op = new ShedOp(20, [6, 6], 6, 8, 2, Profile, Profile, Profile, Profile, "MR250", UmaAgua: true);
        var s = new DocumentSession();
        Assert.True(Proposal.Create(s.Document, "script", "galpão", [op]).Apply(s.History, [0]));
        var d = s.Document;
        var w = d.Members.Values.First();
        var screen = GeneratorEdits.Shed(new Reacao.Editor.Scene.Vec3(0, 0, 0), 20, [6, 6], 6, 8, 2, w.Section, w.Section, w.Section, w.Section, w.Material,
            SupportType.Fixed, monoSlope: true).Apply(ModelDocument.Empty());
        Assert.Equal(screen.Members.Count, d.Members.Count);
        var left = d.Nodes.Values.Where(n => Math.Abs(n.X) < 1e-9).Max(n => n.Z);
        var right = d.Nodes.Values.Where(n => Math.Abs(n.X - 20) < 1e-9).Max(n => n.Z);
        Assert.Equal((6.0, 8.0), (left, right));
        Assert.Throws<ProposalException>(() => Proposal.Create(ModelDocument.Empty(), "teste", "", [op with { Naves = 2 }]));
    }

    // Com panos, o galpão gerado já recebe o vento: seis panos (2 laterais, 2 oitões, 2 águas) formam o volume que o
    // gerador da NBR 6123 pede (antes o usuário tinha de desenhar cada pano à mão).
    [Fact]
    public void Galpao_com_panos_ja_recebe_o_vento()
    {
        var w = SampleModels.Frame().Members.First();
        var d = GeneratorEdits.Shed(new Reacao.Editor.Scene.Vec3(0, 0, 0), 20, [6, 6, 6], 6, 8, 2, w.Section, w.Section, w.Section, w.Section, w.Material,
            SupportType.Fixed, loadPanels: true).Apply(ModelDocument.Empty());
        Assert.Equal(6, d.LoadPanels.Count);
        Assert.Equal(18 * 6 * 2 + (20 * 6 + 20 * 2 / 2.0) * 2 + Math.Sqrt(10 * 10 + 2 * 2) * 18 * 2, d.LoadPanels.Values.Sum(p => Area(p.Outline)), 6);
        var model = ModelBridge.ToModel(d with { Wind = new WindSettings { V0 = 30, Cpi = [0.2, -0.3] } });
        var g = Reacao.Codes.Wind.WindCaseGenerator.Generate(model);
        Assert.NotEmpty(g.Cases);
    }

    // Pedido do coordenador (25/12, contra a segurança): os travamentos das longarinas iam na mesa "de cima" (z local
    // positivo) sem conferir o giro; na parede da direita e no oitão do fim essa mesa era a de dentro. Agora a mesa travada
    // de pilares e pilaretes e a mesa da telha nas longarinas ficam do lado de fora do galpão.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Mesa_travada_pelas_longarinas_fica_do_lado_de_fora(int naves)
    {
        var d = GeneratorEdits.Shed(new Reacao.Editor.Scene.Vec3(0, 0, 0), 15, [6, 6, 6], 6, 7, 4, ShedSweepTests.S("W 310 x 38,7"), ShedSweepTests.S("W 310 x 32,7"),
            ShedSweepTests.S("Ue 200 x 75 x 20 x 2,00"), ShedSweepTests.S("Redondo 12,70"), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned,
            sagRods: 1, girtSpaces: 3, gableEnds: true, gablePost: ShedSweepTests.S("W 200 x 15,0"), naves: naves).Apply(ModelDocument.Empty());
        var (cx, cy) = (15.0 * naves / 2, 9.0);
        var walls = d.Members.Values.Where(m => m.Design?.Role == MemberRole.Column || m.Design?.Role == MemberRole.Purlin && m.RollAngle != 0).ToList();
        var checkedCount = 0;
        foreach (var m in walls)
        {
            var (mx, my) = ((m.Start.X + m.End.X) / 2 - cx, (m.Start.Y + m.End.Y) / 2 - cy);
            // Só conta a mesa virada para a parede onde a barra está; a fila do meio (2 naves) não tem lado de fora.
            var z = m.LocalAxes();
            var side = Math.Abs(z[2, 0]) > 0.99 ? Math.Abs(Math.Abs(mx) - 15.0 * naves / 2) < 1e-6 : Math.Abs(z[2, 1]) > 0.99 && Math.Abs(Math.Abs(my) - 9) < 1e-6;
            if (!side)
                continue;
            // Mesa travada: a de z positivo na longarina (onde está a telha); no pilar, a que tem os travamentos.
            var sign = m.Design?.LateralBuckling?.Bottom?.BracePositions is { Count: > 0 } ? -1 : 1;
            Assert.True(sign * (z[2, 0] * mx + z[2, 1] * my) > 0, $"barra {m.Id} {m.Design?.Role} em ({m.Start.X}, {m.Start.Y}): z local ({z[2, 0]:0.##}, {z[2, 1]:0.##})");
            checkedCount++;
        }

        Assert.True(checkedCount > 20);
        Assert.Contains(walls, m => m.Design?.LateralBuckling?.Top?.BracePositions is { Count: > 0 } && m.Design.Role == MemberRole.Column);
        Assert.Contains(walls, m => m.Design?.LateralBuckling?.Bottom?.BracePositions is { Count: > 0 } && m.Design.Role == MemberRole.Column);
    }

    private static double Area(IReadOnlyList<Vector3> o)
    {
        var n = new Reacao.Editor.Scene.Vec3(0, 0, 0);
        for (var i = 0; i < o.Count; i++)
            n += Reacao.Editor.Scene.Vec3.Cross(new(o[i].X, o[i].Y, o[i].Z), new(o[(i + 1) % o.Count].X, o[(i + 1) % o.Count].Y, o[(i + 1) % o.Count].Z));
        return n.Length / 2;
    }
}
