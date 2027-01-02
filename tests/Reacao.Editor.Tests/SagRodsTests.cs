using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Linhas de corrente no gerador de galpão: as terças se dividem nas correntes e cada terça vira uma peça, com a mesa
/// superior travada nas correntes. O índice de esbeltez KL/r (ABNT NBR 8800:2024, 5.3.4) passa a usar a distância
/// entre correntes no eixo fraco e a terça inteira no forte; as correntes só trabalham à tração (a verificação da barra
/// redonda à tração é da fachada de aço).
/// </summary>
public sealed class SagRodsTests
{
    private static Section S(string designation) => ProfileCatalogs.FindAll(designation).First().ToCoreSection();

    private static ModelDocument Shed(int sagRods, int girtSpaces = 0, bool gableEnds = false, bool hinged = false) => GeneratorEdits.Shed(new Vec3(0, 0, 0), 20, [6, 6, 6], 6, 7.5, 2,
        S("W 360 x 32,9"), S("W 410 x 46,1"), S("U 152 x 12,2"), S("L 50,80 x 4,76"), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned,
        sagRods: sagRods, sagRod: S("Redondo 12,70"), girtSpaces: girtSpaces, gableEnds: gableEnds, simplySupportedPurlins: hinged).Apply(ModelDocument.Empty());

    // Compressão de 1 kN constante em todas as barras, só para medir a esbeltez.
    private sealed class Axial(ModelDocument d) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var m = d.Members[memberId];
            var n = m.AxialLimit == AxialLimit.TensionOnly ? 1.0 : -1.0;
            return [new(0, n, 0, 0, 0, 0, 0), new(m.Length, n, 0, 0, 0, 0, 0)];
        }
    }

    [Fact]
    public void Correntes_travam_as_tercas_e_trabalham_a_tracao()
    {
        var without = Shed(0);
        var with = Shed(2);

        // Os pilares dos 4 pórticos (todos com pé de X, 5 cm acima da base) já são peças; as terças viram peças com as correntes.
        Assert.Equal(8, without.Pieces.Count);
        Assert.Equal(8 + 3 * 5, with.Pieces.Count); // mais uma peça por terça e módulo
        var rods = with.Members.Values.Where(m => m.Section.Name == "Redondo 12,70").ToList();
        Assert.Equal(3 * 2 * 4, rods.Count); // 2 linhas por módulo, 4 trechos de beiral a beiral
        Assert.All(rods, r => Assert.Equal(AxialLimit.TensionOnly, r.AxialLimit));
        Assert.All(rods, r => Assert.True(r.Design!.Pretensioned)); // barra redonda apertada: sem o limite de 300
        Assert.All(with.Members.Values.Where(m => m.Section.Name == "L 50,80 x 4,76"), m => Assert.False(m.Design?.Pretensioned ?? false));
        Assert.Equal(with.Members.Count, without.Members.Count + 3 * 5 * 2 + rods.Count);

        var u = ProfileCatalogs.FindAll("U 152 x 12,2").First().Properties;
        double Slenderness(ModelDocument d, Member m)
        {
            var model = ModelBridge.ToModel(d);
            var r = new SteelMemberDesigner().Check(model, new Axial(d), [m.Id], TestContext.Current.CancellationToken).Single();
            return r.Checks.Single(c => c.Id == "nbr8800.esbeltez").Utilization;
        }

        var purlin = without.Members.Values.First(m => m.Design?.Role == MemberRole.Purlin);
        var part = with.Members.Values.First(m => m.Design?.Role == MemberRole.Purlin);
        double rx = Math.Sqrt(u.Ix / u.Area), ry = Math.Sqrt(u.Iy / u.Area);
        Assert.Equal(Math.Max(6 / rx, 6 / ry) / 200, Slenderness(without, purlin), 3);
        Assert.Equal(Math.Max(6 / rx, 2 / ry) / 200, Slenderness(with, part), 3); // eixo forte pela terça, fraco pelas correntes
    }

    [Fact]
    public void Longarinas_dividem_os_pilares_e_recebem_correntes()
    {
        var plain = Shed(0);
        var shed = Shed(2, girtSpaces: 3); // longarinas a 2 m e 4 m (a de 6 m é a terça do beiral)

        var girts = shed.Members.Values.Where(m => m.Design?.Role == MemberRole.Purlin && Math.Abs(Math.Sin(m.RollAngle)) > 0.5).ToList();
        Assert.Equal(3 * 2 * 2 * 3, girts.Count); // 3 módulos × 2 paredes × 2 alturas × 3 partes
        // Deitadas, com a mesa da telha para fora: 90° numa parede e 270° na outra.
        Assert.Equal(new[] { Math.PI / 2, 3 * Math.PI / 2 }, girts.Select(g => g.RollAngle).Distinct().Order());
        Assert.Equal(new[] { 2.0, 4.0 }, girts.Select(g => g.Start.Z).Distinct().Order());

        // Correntes verticais 2→4→6 m em cada linha: 3 módulos × 2 paredes × 2 linhas × 2 trechos.
        var wallRods = shed.Members.Values.Where(m => m.Section.Name == "Redondo 12,70" && m.Start.X == m.End.X && m.Start.Y == m.End.Y).ToList();
        Assert.Equal(3 * 2 * 2 * 2, wallRods.Count);

        // Pilar dividido em 4 partes (as longarinas e o pé do X, 5 cm acima da base), unidas numa peça: 8 pilares, 15 terças e
        // 12 longarinas.
        var columns = shed.Members.Values.Where(m => m.Design?.Role == MemberRole.Column).ToList();
        Assert.Equal(8 * 4, columns.Count);
        Assert.Equal(8 + 15 + 12, shed.Pieces.Count);
        Assert.All(columns, c => Assert.Contains(shed.Pieces, p => p.Members.Contains(c.Id)));

        // Os apoios ficam só nos pés dos pilares, como sem longarinas.
        Assert.Equal(plain.Supports.Count, shed.Supports.Count);
        Assert.All(shed.Supports.Keys, id => Assert.Equal(0.0, shed.Nodes[id].Z));
    }

    [Fact]
    public void Oitoes_ganham_pilaretes_pares_fora_da_cumeeira()
    {
        var side = Shed(2, girtSpaces: 3);
        var shed = Shed(2, girtSpaces: 3, gableEnds: true);

        // Sem número dado: o menor par com vão até o maior módulo (6 m) num vão de 20 m são 4 pilaretes, a cada 4 m;
        // nenhum sob a cumeeira (x = 10 m), divididos nas longarinas de 2 e 4 m; os dois do meio (topo a 7,2 m), também na de 6 m.
        var posts = shed.Members.Values.Where(m => m.Design?.Role == MemberRole.Column && m.RollAngle != 0).ToList();
        Assert.Equal(2 * (4 * 3 + 2), posts.Count);
        Assert.Equal(new[] { 4.0, 8.0, 12.0, 16.0 }, posts.Select(p => p.Start.X).Distinct().Order());

        // O topo fica na viga do pórtico da ponta, que se divide ali: 6 + 1,5 × (1 − 2/10) = 7,2 m em x = 8 m.
        var top = posts.Where(p => p.Start.X == 8.0 && p.Start.Y == 0).MaxBy(p => p.End.Z)!;
        Assert.Equal(7.2, top.End.Z, 9);
        Assert.Contains(shed.Members.Values, m => m.Design?.Role == MemberRole.Beam && (m.Start.Id == top.End.Id || m.End.Id == top.End.Id));
        Assert.Equal(new EndConnection(Fx: 0, My: 0, Mz: 0), top.ConnectionAtEnd); // furo oblongo: só a reação horizontal

        // Longarinas do oitão: 2 alturas × 5 vãos de 4 m × 2 oitões, de pilar a pilarete, sem correntes, e no triângulo uma a
        // 6 m entre os dois pilaretes do meio de cada oitão.
        var gableGirts = shed.Members.Values.Where(m => m.RollAngle != 0 && m.Design?.Role == MemberRole.Purlin && m.Start.Y == m.End.Y).ToList();
        Assert.Equal(20 + 2, gableGirts.Count);
        Assert.All(gableGirts, g => Assert.Equal(4.0, g.Length, 9));

        Assert.Equal(side.Pieces.Count + 8, shed.Pieces.Count);
        Assert.Equal(side.Supports.Count + 8, shed.Supports.Count); // apoio no pé de cada pilarete
        Assert.All(shed.Supports.Keys, id => Assert.Equal(0.0, shed.Nodes[id].Z));

        // Número ímpar poria um pilarete sob a cumeeira: recusado com aviso.
        var e = Assert.Throws<ArgumentException>(() => GeneratorEdits.ShedLines(new Vec3(0, 0, 0), 20, [6, 6, 6], 6, 7.5, 2, gableEnds: true, gablePosts: 3));
        Assert.Contains("cumeeira", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Tercas_biapoiadas_e_pilares_travados_nas_longarinas()
    {
        var shed = Shed(2, girtSpaces: 3, hinged: true);

        // Cada terça e longarina (peça de 3 partes) liberada só nas pontas que apoiam no pórtico.
        var spans = shed.Pieces.Where(p => shed.Members[p.Members[0]].Design?.Role == MemberRole.Purlin).ToList();
        Assert.Equal(15 + 12, spans.Count);
        foreach (var p in spans)
        {
            var parts = p.Members.Select(id => shed.Members[id]).ToList();
            Assert.Equal(new EndConnection(Mx: 0, My: 0, Mz: 0), parts[0].ConnectionAtStart); // sem torção na terça
            Assert.Equal(EndConnection.Pinned, parts[^1].ConnectionAtEnd);
            Assert.Equal(EndConnection.Rigid, parts[0].ConnectionAtEnd); // nas correntes a terça é contínua
        }

        // Pilar de 6 m dividido nas longarinas de 2 e 4 m e no pé do X (0,05 m): travamentos neles, na coordenada do pilar.
        var column = shed.Pieces.First(p => shed.Members[p.Members[0]].Design?.Role == MemberRole.Column);
        Assert.All(column.Members, id => Assert.Equal(new[] { 0.05, 2.0, 4.0 }, shed.Members[id].Design!.LateralBuckling!.Top!.BracePositions!.Select(x => Math.Round(x, 9))));
    }
}
