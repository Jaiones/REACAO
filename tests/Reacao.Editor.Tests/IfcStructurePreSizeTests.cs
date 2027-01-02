using System.Text.RegularExpressions;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Proposta pela arquitetura com pré-dimensionamento (<see cref="Reacao.Codes.Concrete.PreDesign"/>): três pavimentos de
/// 3 m com 2 × 2 panos de 6 m, paredes de 15 cm, C25. Valores à mão pelas fórmulas da fonte (Pelizaro e Cunha, Horizonte
/// Científico UFU, 2017, Tabelas 10 e 15, Eq. 2 e 3; laje por Pinheiro, Muzardo e Santos, 2003, citados por Araújo, TCC UFC,
/// 2018, Eq. 4 e 6), com qT 12 kN/m², qc 1,5 kN/m², ρ 2 % e fsd 420 MPa:
/// σid = 0,85·25000/1,4 + 0,02·(420000 − 15179) = 23275 kPa.
/// </summary>
public sealed class IfcStructurePreSizeTests
{
    private static IfcStructureLayout Grid()
    {
        var columns = new List<IfcProposedColumn>();
        var beams = new List<IfcProposedBeam>();
        var slabs = new List<IfcProposedSlab>();
        string[] names = ["P1", "P2", "P3"];
        for (var k = 0; k < 3; k++)
        {
            var (bottom, top) = (3.0 * k, 3.0 * (k + 1));
            for (var i = 0; i <= 2; i++)
                for (var j = 0; j <= 2; j++)
                {
                    columns.Add(new(names[k], 6 * i, 6 * j, bottom, top));
                    if (i < 2) beams.Add(new(names[k], 6 * i, 6 * j, 6 * (i + 1), 6 * j, top, 0.15));
                    if (j < 2) beams.Add(new(names[k], 6 * i, 6 * j, 6 * i, 6 * (j + 1), top, 0.15));
                    if (i < 2 && j < 2)
                        slabs.Add(new(names[k], [(6 * i, 6 * j), (6 * (i + 1), 6 * j), (6 * (i + 1), 6 * (j + 1)), (6 * i, 6 * (j + 1))], top, 6, 6));
                }
        }

        return new(columns, beams, slabs, []);
    }

    private static string Section(IReadOnlyList<ProposalOperation> ops, double x, double y, double z1, double z2) =>
        ops.OfType<AddMemberOp>().Single(o => o.Xi == x && o.Yi == y && o.Zi == z1 && o.Zf == z2 && o.Xf == x && o.Yf == y).Secao!;

    [Fact]
    public void Pieces_are_pre_sized_from_span_area_and_floors_above()
    {
        var (ops, items) = IfcStructureProposal.Build(ModelDocument.Empty(), Grid(), IfcStructureChoice.Concrete, preSize: true);

        // Pilar do térreo com dois pavimentos acima: Nd = 1,4·Ai·(12·2,7 + 1,5) = 47,46·Ai.
        // Intermediário, Ai = 36 m²: Ac = 1,4·1708,6/23275 = 0,1028 m² → 35 × 35.
        Assert.Equal("Ret 35x35", Section(ops, 6, 6, 0, 3));
        // Extremidade, Ai = 18 m²: Ac = 2,2·854,3/23275 = 0,0808 m² → 30 × 30; a viga em Y termina nele, e o lado em Y cresce
        // para as barras de cima dela dobrarem no pilar: gancho de φ10 em C25, 0,7·ℓb = 0,7·(10/4)·(434,8/2,885) = 26,4 cm,
        // + 5 cm → 35 (NBR 6118:2023, 9.4.2.5). Com giro zero, b fica em Y: Ret 35x30.
        Assert.Equal("Ret 35x30", Section(ops, 6, 0, 0, 3));
        // Canto, Ai = 9 m²: Ac = 3,4·427,1/23275 = 0,0624 m² → 25 × 25, e as duas vigas terminam nele: 35 × 35.
        Assert.Equal("Ret 35x35", Section(ops, 0, 0, 0, 3));
        // Último pavimento, intermediário: Nd = 1,4·36·(12·0,7 + 1,5) = 499 kN, Ac = 0,030 < 0,036 m² (13.2.3) → 20 × 20.
        Assert.Equal("Ret 20x20", Section(ops, 6, 6, 6, 9));

        // Viga de borda (uma laje): 10,5 % de 6 m = 63 → 65 cm; interna (duas lajes): 11,5 % = 69 → 70 cm; largura da parede.
        var beams = ops.OfType<AddMemberOp>().Where(o => o.Funcao == "viga" && o.Zi == 3).ToList();
        Assert.Equal("Ret 15x65", beams.Single(o => o.Yi == 0 && o.Yf == 0 && o.Xi == 0).Secao);
        Assert.Equal("Ret 15x70", beams.Single(o => o.Yi == 6 && o.Yf == 6 && o.Xi == 0).Secao);

        // Laje 6 × 6 sem engaste: d = 2,5·mín(6; 0,7·6)/100 = 0,105 m, h = d + 3 cm = 13,5 → 14 cm.
        Assert.All(ops.OfType<PlateOp>(), p => Assert.Equal(0.14, p.Espessura, 6));

        // Cada operação leva o pavimento e o tipo, para aprovar por pavimento e por tipo.
        Assert.Equal(ops.Count, items.Count);
        Assert.Equal(27, items.Count(i => i.Kind == "pilar"));
        Assert.Equal(12, items.Count(i => i.Kind == "viga" && i.Storey == "P2"));
        Assert.Equal(("P1", "apoio"), items[^1]);
    }

    [Fact]
    public void Fixed_sections_and_steel_keep_the_fields()
    {
        // aço com seção escolhida pelo usuário fica com ela (o de partida é dimensionado: teste abaixo)
        var mine = IfcStructureChoice.Steel with { Column = "W 250 x 73,0" };
        var (ops, _) = IfcStructureProposal.Build(ModelDocument.Empty(), Grid(), mine, preSize: true, slabs: false);
        Assert.All(ops.OfType<AddMemberOp>().Where(o => o.Funcao == "pilar"), o => Assert.Equal(mine.Column, o.Secao));
        Assert.DoesNotContain(ops, o => o is PlateOp);

        var fixedOps = IfcStructureProposal.Build(ModelDocument.Empty(), Grid(), IfcStructureChoice.Concrete, preSize: false).Operations;
        Assert.All(fixedOps.OfType<AddMemberOp>().Where(o => o.Funcao == "pilar"), o => Assert.Equal("Ret 20x40", o.Secao));
    }

    /// <summary>
    /// Aço com as seções de partida: pilar do térreo intermediário (Ai = 36 m², dois pavimentos acima), γcorr·Nd = 1,4 ·
    /// 1,4·36·(12·2,7 + 1,5) = 2392 kN. Pela NBR 8800:2024 (5.3.3, Q = 1, fy = 345 MPa, γa1 = 1,10), com as propriedades do
    /// catálogo Gerdau: W 200 x 71,0 (A = 91,0 cm², ry = 5,28 cm, L/r = 57, χ ≈ 0,78) dá 2,2 MN e não basta; W 250 x 73,0
    /// (A = 92,7 cm², ry = 6,46 cm, L/r = 46, χ ≈ 0,86) dá 2,5 MN e é o mais leve que passa. Viga de 6 m fica na de partida
    /// (W 360 x 44,6: d = 352 mm ≥ 6/20 e L/ry = 600/3,76 = 160 > 150 → troca).
    /// </summary>
    [Fact]
    public void Steel_columns_and_beams_come_from_length_and_load()
    {
        var (ops, _) = IfcStructureProposal.Build(ModelDocument.Empty(), Grid(), IfcStructureChoice.Steel, preSize: false);
        Assert.Equal("W 250 x 73,0", Section(ops, 6, 6, 0, 3));
        var beam = ops.OfType<AddMemberOp>().First(o => o.Funcao == "viga").Secao!;
        var p = Reacao.Catalogs.Profiles.ProfileCatalogs.Gerdau.Find(beam);
        Assert.True(p.Properties.Height >= 6.0 / 20 && 6.0 / Math.Sqrt(Math.Min(p.Properties.Ix, p.Properties.Iy) / p.Properties.Area) <= 150, beam);
        // seções trocadas pelo usuário ficam como estão
        var (fixedOps, _) = IfcStructureProposal.Build(ModelDocument.Empty(), Grid(), IfcStructureChoice.Steel with { Column = "W 310 x 97,0" }, preSize: false);
        Assert.All(fixedOps.OfType<AddMemberOp>().Where(o => o.Funcao == "pilar"), o => Assert.Equal("W 310 x 97,0", o.Secao));
    }

    /// <summary>
    /// Pontos de partida que a verificação do Duplex reprovava (01/01/2027): vigas de 25 cm onde as barras do pilar precisam
    /// ancorar, viga que apoia outra mais baixa que ela, pilar quadrado de 20 cm no fim de uma viga, laje de 8 cm e pilar em
    /// parede torta. Ancoragem de φ10 em C25 (NBR 6118:2023, 9.4.2.4 e 9.4.2.5): fctd = 0,21·25^(2/3)/1,4 = 1,282 MPa,
    /// fbd = 2,25·1,282 = 2,885 MPa, ℓb = (10/4)·434,8/2,885 = 37,7 cm; com gancho, 0,7·ℓb = 26,4 cm.
    /// </summary>
    [Fact]
    public void Starting_sections_leave_room_for_anchorage()
    {
        // Sala de 3 × 3 m, dois pavimentos; o pilar do meio da viga de cima (1,5; 3) nasce nela, e a viga em x = 1,5 chega na
        // de y = 0 sem pilar embaixo.
        IfcProposedColumn C(string s, double x, double y, double b, double t) => new(s, x, y, b, t);
        IfcProposedBeam B(string s, double x1, double y1, double x2, double y2, double z) => new(s, x1, y1, x2, y2, z, 0.2);
        var layout = new IfcStructureLayout(
            [C("T", 0, 0, 0, 3), C("T", 3, 0, 0, 3), C("T", 0, 3, 0, 3), C("T", 3, 3, 0, 3), C("S", 1.5, 3, 3, 6)],
            [B("T", 0, 0, 1.5, 0, 3), B("T", 1.5, 0, 3, 0, 3), B("T", 0, 3, 1.5, 3, 3), B("T", 1.5, 3, 3, 3, 3), B("T", 0, 0, 0, 3, 3), B("T", 3, 0, 3, 3, 3),
             B("T", 1.5, 0, 1.5, 3, 3), B("S", 1.5, 3, 1.5, 4, 6)],
            [new IfcProposedSlab("T", [(0, 0), (1.5, 0), (1.5, 3), (0, 3)], 3, 1.5, 3)], []);
        var (ops, _) = IfcStructureProposal.Build(ModelDocument.Empty(), layout, IfcStructureChoice.Concrete, preSize: true);
        string Beam(double x1, double y1, double x2, double y2, double z) => ops.OfType<AddMemberOp>()
            .Single(o => o.Funcao == "viga" && o.Zi == z && o.Xi == x1 && o.Yi == y1 && o.Xf == x2 && o.Yf == y2).Secao!;
        AddMemberOp Column(double x, double y, double z) => ops.OfType<AddMemberOp>().Single(o => o.Funcao == "pilar" && o.Xi == x && o.Yi == y && o.Zi == z);

        // o pilar de cima nasce nesta viga: ℓb + 6,5 cm = 44,2 → 45 cm (o vão de 1,5 m daria 25)
        Assert.Equal("Ret 20x45", Beam(1.5, 3, 3, 3, 3));
        // topo do último lance do pilar de cima: gancho + 6,5 cm = 32,9 → 35 cm
        Assert.Equal("Ret 20x35", Beam(1.5, 3, 1.5, 4, 6));
        // a viga de x = 1,5 apoia na de y = 0 sem pilar: a de y = 0 fica com a altura dela (45, pelo pilar que nasce na ponta de cima)
        Assert.Equal("Ret 20x45", Beam(0, 0, 1.5, 0, 3));
        // pilar de canto de 20 cm em que as duas vigas terminam: lado de gancho + 5 cm = 31,4 → 35 cm nas duas direções
        Assert.Equal("Ret 35x35", Column(0, 0, 0).Secao);
        // laje de 1,5 m daria 8 cm; fica em 9 (duas camadas de φ10 e 2,5 cm de cobrimento nas duas faces)
        Assert.Equal(0.09, Assert.Single(ops.OfType<PlateOp>()).Espessura, 6);
    }

    /// <summary>Pilar em parede torta (30°) sai deitado nela: o lado maior ao longo da viga, com o giro.</summary>
    [Fact]
    public void Column_in_a_skewed_wall_is_turned_along_it()
    {
        var (c, s) = (Math.Cos(Math.PI / 6), Math.Sin(Math.PI / 6));
        var layout = new IfcStructureLayout([new("T", 0, 0, 0, 3), new("T", 4 * c, 4 * s, 0, 3)], [new("T", 0, 0, 4 * c, 4 * s, 3, 0.2)], [], []);
        var (ops, _) = IfcStructureProposal.Build(ModelDocument.Empty(), layout, IfcStructureChoice.Concrete, preSize: true);
        var column = ops.OfType<AddMemberOp>().First(o => o.Funcao == "pilar" && o.Xi == 0);
        // a viga termina nele: 35 cm ao longo dela (h, no x local girado de 30°), 20 de través
        Assert.Equal("Ret 20x35", column.Secao);
        Assert.Equal(30, column.Rotacao!.Value, 6);
    }

    /// <summary>
    /// Pilar embutido em parede fina (NBR 6118:2023, 13.2.3 e Tabela 13.1: lado de 14 a 19 cm com os esforços majorados por
    /// γn = 1,95 − 0,05·b, b em cm, e área de ao menos 360 cm²). Casa de dois pavimentos de 2,8 m, sala de 8 × 4 m, paredes de
    /// 12 cm, pilar no meio das paredes compridas. No térreo, em (4; 0): laje de 32 m² por 6 pilares = 5,33 m², extremidade,
    /// um pavimento acima: Nd = 1,4·5,33·(12·1,7 + 1,5) = 163,5 kN, Ac = 2,2·163,5/23275 = 0,0155 m² (Pelizaro e Cunha, 2017,
    /// Eq. 2 e 3, Tabela 10); × γn(14) = 1,25 → 0,0193 m², abaixo de 0,036: 0,036/0,14 = 25,7 → 30 cm. λ = 3,46·2,8/0,14 = 69,2,
    /// até <see cref="IfcStructureProposal.ThinSlenderness"/>. Conferido na verificação do concreto (análise da casa com 4 kN/m
    /// de parede nas vigas e 1 + 1,5 kN/m² na laje): o 14 × 30 passa com aproveitamento 0,78.
    /// </summary>
    /// <summary>
    /// Prumada com o lance de cima girado (viga de cima na diagonal, a de baixo em X): cada lance pela própria viga saía com
    /// outro giro, e o de cima passava para fora do de baixo (LANCE_DE_CIMA_MAIOR na verificação; Esplanades, 52 pilares).
    /// O de baixo fica no giro do de cima e com cada lado pelo menos o dele. Geometria conferida à mão.
    /// </summary>
    [Fact]
    public void Lower_column_covers_the_one_above()
    {
        IfcProposedColumn[] columns = [new("T", 0, 0, 0, 3), new("T", 5, 0, 0, 3), new("S", 0, 0, 3, 6), new("S", 3, 3, 3, 6)];
        IfcProposedBeam[] beams = [new("T", 0, 0, 5, 0, 3, 0.2), new("S", 0, 0, 3, 3, 6, 0.2)];
        var layout = new IfcStructureLayout(columns, beams, [], []);
        var ops = IfcStructureProposal.Build(ModelDocument.Empty(), layout, IfcStructureChoice.Concrete, preSize: true).Operations.OfType<AddMemberOp>().ToList();
        var (lower, upper) = (ops.Single(o => o.Funcao == "pilar" && o.Xi == 0 && o.Yi == 0 && o.Zi == 0), ops.Single(o => o.Funcao == "pilar" && o.Xi == 0 && o.Yi == 0 && o.Zi == 3));
        Assert.Equal(45, upper.Rotacao!.Value, 6);
        Assert.Equal(upper.Rotacao, lower.Rotacao);
        static (int B, int H) Dims(string s) => Regex.Match(s, @"^Ret (\d+)x(\d+)$") is var m ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : default;
        var (l, u) = (Dims(lower.Secao!), Dims(upper.Secao!));
        Assert.True(l.B >= u.B && l.H >= u.H, $"{lower.Secao} sob {upper.Secao}");
    }

    [Fact]
    public void Column_in_a_thin_wall_is_14_cm_up_to_the_top()
    {
        var columns = new List<IfcProposedColumn>();
        var beams = new List<IfcProposedBeam>();
        var slabs = new List<IfcProposedSlab>();
        foreach (var (s, bottom, top) in new[] { ("T", 0.0, 2.8), ("S", 2.8, 5.6) })
        {
            foreach (var (x, y) in new[] { (0.0, 0.0), (4.0, 0.0), (8.0, 0.0), (0.0, 4.0), (4.0, 4.0), (8.0, 4.0) })
                columns.Add(new(s, x, y, bottom, top));
            foreach (var y in new[] { 0.0, 4.0 })
            {
                beams.Add(new(s, 0, y, 4, y, top, 0.12));
                beams.Add(new(s, 4, y, 8, y, top, 0.12));
            }
            beams.Add(new(s, 0, 0, 0, 4, top, 0.12));
            beams.Add(new(s, 8, 0, 8, 4, top, 0.12));
            slabs.Add(new(s, [(0, 0), (4, 0), (8, 0), (8, 4), (4, 4), (0, 4)], top, 8, 4));
        }

        var layout = new IfcStructureLayout(columns, beams, slabs, []);
        var (ops, _) = IfcStructureProposal.Build(ModelDocument.Empty(), layout, IfcStructureChoice.Concrete, preSize: true);
        // último lance também fino, com 50 cm ao longo da parede (no 14 × 30 as barras engrossavam e não ancoravam na viga),
        // e a viga do topo tão larga quanto ele, para as barras dobrarem dentro dela
        Assert.Equal("Ret 14x50", Section(ops, 4, 0, 2.8, 5.6));
        Assert.Contains(ops.OfType<AddMemberOp>(), o => o.Funcao == "viga" && o.Zi == 5.6 && o.Secao!.StartsWith("Ret 14x", StringComparison.Ordinal));
        // e com 50 cm de altura, para as barras do pilar fino ancorarem no topo (no Duplex, 16 × 50 sob viga de 45 cm reprovava)
        Assert.Contains(ops.OfType<AddMemberOp>(), o => o.Funcao == "viga" && o.Zi == 5.6 && o.Secao == "Ret 14x50");
        Assert.DoesNotContain(ops.OfType<AddMemberOp>(), o => o.Funcao == "viga" && o.Zi == 2.8 && o.Secao!.StartsWith("Ret 14x", StringComparison.Ordinal));
        // o de baixo (14 × 30 pela carga) cobre o de cima
        Assert.Equal("Ret 14x50", Section(ops, 4, 0, 0, 2.8));

        // a alternativa: lado mínimo de 19 cm, saliente na parede de 12
        var (wide, _) = IfcStructureProposal.Build(ModelDocument.Empty(), layout, IfcStructureChoice.Concrete with { ThinColumns = false }, preSize: true);
        Assert.Equal("Ret 20x20", Section(wide, 4, 0, 0, 2.8));
    }

    /// <summary>
    /// Viga reta que passa por um nó sem pilar, onde outra chega de lado: as duas metades saíam com alturas diferentes pelo vão
    /// de cada uma (Esplanades, 20 × 35 e 20 × 40), e o detalhamento tomava a que chega de lado como apoio da metade mais alta
    /// (ANCORAGEM_APOIO_PENDENTE). Ficam com a mesma altura, a maior. Geometria conferida à mão.
    /// </summary>
    [Fact]
    public void Straight_beam_through_a_node_keeps_one_height()
    {
        // pilar que nasce na metade da direita: ela sobe até as esperas ancorarem, e a da esquerda ficava mais baixa
        IfcProposedColumn[] columns = [new("T", 0, 0, 0, 3), new("T", 8, 0, 0, 3), new("T", 2, 4, 0, 3), new("S", 5, 0, 3, 6)];
        IfcProposedBeam[] beams = [new("T", 0, 0, 2, 0, 3, 0.2), new("T", 2, 0, 8, 0, 3, 0.2), new("T", 2, 0, 2, 4, 3, 0.2), new("S", 5, 0, 5, 3, 6, 0.2)];
        var ops = IfcStructureProposal.Build(ModelDocument.Empty(), new IfcStructureLayout(columns, beams, [], []), IfcStructureChoice.Concrete, preSize: true)
            .Operations.OfType<AddMemberOp>().Where(o => o.Funcao == "viga" && o.Yi == 0 && o.Yf == 0 && o.Zi == 3 && Math.Abs(o.Xf - 2) < 1e-9).ToList();
        ops.AddRange(IfcStructureProposal.Build(ModelDocument.Empty(), new IfcStructureLayout(columns, beams, [], []), IfcStructureChoice.Concrete, preSize: true)
            .Operations.OfType<AddMemberOp>().Where(o => o.Funcao == "viga" && o.Yi == 0 && o.Yf == 0 && o.Zi == 3 && Math.Abs(o.Xi - 2) < 1e-9));
        Assert.Equal(2, ops.Count);
        Assert.Equal(ops[0].Secao, ops[1].Secao);
    }
    /// <summary>
    /// Arranque de 1,20 m (do bloco ao baldrame, como no Esplanades) parte de 25 × 40, e o lance de 3 m de cima segue pela carga:
    /// o arranque rígido atrai o momento do pórtico e o 20 × 20 saía com barras que não ancoravam no topo (medido no Esplanades).
    /// </summary>
    [Fact]
    public void Short_starter_column_starts_at_25_by_40()
    {
        IfcProposedColumn[] columns = [new("B", 0, 0, -1.2, 0), new("T", 0, 0, 0, 3), new("B", 5, 0, -1.2, 0), new("T", 5, 0, 0, 3)];
        IfcProposedBeam[] beams = [new("B", 0, 0, 5, 0, 0, 0.2), new("T", 0, 0, 5, 0, 3, 0.2)];
        var ops = IfcStructureProposal.Build(ModelDocument.Empty(), new IfcStructureLayout(columns, beams, [], []), IfcStructureChoice.Concrete, preSize: true)
            .Operations.OfType<AddMemberOp>().Where(o => o.Funcao == "pilar").ToList();
        static int[] Sides(AddMemberOp o) => [.. o.Secao!["Ret ".Length..].Split('x').Select(int.Parse).Order()];
        var starters = ops.Where(o => Math.Abs(Math.Min(o.Zi, o.Zf) + 1.2) < 1e-9).ToList();
        Assert.Equal(2, starters.Count);
        Assert.All(starters, o => Assert.True(Sides(o)[0] >= 25 && Sides(o)[1] >= 40, o.Secao));
        Assert.Contains(ops, o => Math.Abs(Math.Min(o.Zi, o.Zf)) < 1e-9 && Sides(o)[1] < 40);
    }

    /// <summary>
    /// Último pavimento com pilar no batente a 0,9 m do canto (Esplanades): a ancoragem das barras dos pilares que terminam ali
    /// conta pela viga mais funda do nó (ConcreteMemberDesigner, ANCORAGEM_TOPO_PILAR), então só as vigas longas sobem aos
    /// 35 cm; a de 0,9 m fica com a mínima de 25 cm e ℓ/h = 3,6, fora da viga-parede (NBR 6118:2023, 22.4.1, ℓ/h &lt; 3 na
    /// contínua). Geometria conferida à mão.
    /// </summary>
    [Fact]
    public void Short_beam_beside_a_longer_one_does_not_rise_for_the_column_anchorage()
    {
        IfcProposedColumn[] columns = [new("T", 0, 0, 0, 3), new("T", 0.9, 0, 0, 3), new("T", 5, 0, 0, 3), new("T", 0, 4, 0, 3), new("T", 5, 4, 0, 3)];
        IfcProposedBeam[] beams = [new("T", 0, 0, 0.9, 0, 3, 0.2), new("T", 0.9, 0, 5, 0, 3, 0.2), new("T", 0, 0, 0, 4, 3, 0.2), new("T", 5, 0, 5, 4, 3, 0.2), new("T", 0, 4, 5, 4, 3, 0.2)];
        var layout = new IfcStructureLayout(columns, beams, [], []);
        var ops = IfcStructureProposal.Build(ModelDocument.Empty(), layout, IfcStructureChoice.Concrete, preSize: true).Operations.OfType<AddMemberOp>()
            .Where(o => o.Funcao == "viga").ToList();
        double H(AddMemberOp o) => double.Parse(o.Secao!.Split('x')[1], System.Globalization.CultureInfo.InvariantCulture) / 100;
        var shortBeam = ops.Single(o => Math.Abs(Math.Abs(o.Xf - o.Xi) - 0.9) < 1e-9);
        Assert.True(0.9 / H(shortBeam) >= 3, shortBeam.Secao);
        var anchor = IfcStructureProposal.AnchorHeight(layout, beams[1], 25);
        Assert.True(anchor >= 0.35, $"{anchor}");
        Assert.Equal(0, IfcStructureProposal.AnchorHeight(layout, beams[0], 25));
    }
}
