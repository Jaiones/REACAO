using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Ligações do galpão completo do gerador (linhas de corrente, pilaretes de oitão, cumeeira com terças).
/// </summary>
public class ShedAccessoriesTests
{
    internal static Section S(string designation) => ProfileCatalogs.FindAll(designation).First().ToCoreSection();

    internal static readonly Material Steel = SteelGrades.MR250.ToCoreMaterial();

    // Tração n em toda barra, nas duas pontas.
    private sealed class Axial(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, 0, 0, 0, 0, 0), new SectionForces(1, n, 0, 0, 0, 0, 0) };
    }

    /// <summary>
    /// Conta fechada: barra redonda de 12,7 mm em MR250 (f_y = 250, f_u = 400 MPa), A_b = π·0,0127²/4 = 1,2668e−4 m².
    /// Rosca (NBR 8800:2024, 6.3.3.1): 0,75·A_b·f_u/1,35 = 28,15 kN, abaixo de A_b·f_y/1,10 = 28,79 kN. Rasgamento da
    /// alma de 2,25 mm sob a arruela de 2·12,7 = 25,4 mm (NBR 14762:2010, 10.5.3.2): 1,5·0,00225·0,0254·400e3/2,00 = 17,145 kN.
    /// </summary>
    [Fact]
    public void Corrente_verifica_rosca_e_rasgamento_da_alma_em_conta_fechada()
    {
        var trail = SagRodDesign.Check(0.0127, "MR250", 0.00225, "MR250", [10, 12]);
        var threads = trail.All().Where(s => s.Title.StartsWith("Tração na barra", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, threads.Count);
        Assert.Equal(28.15, threads[0].Value, 2);
        var web = trail.All().Single(s => s.Title == "Rasgamento da alma sob a arruela");
        Assert.Equal(17.145, web.Value, 3);
        Assert.Equal(12 / 17.145, web.Verdict!.Utilization, 3);
        Assert.True(trail.Verdict!.Ok);
        Assert.False(SagRodDesign.Check(0.0127, "MR250", 0.00225, "MR250", [18]).Verdict!.Ok);
    }

    [Fact]
    public void Gera_corrente_na_terça_contínua_e_na_terça_da_ponta()
    {
        var model = new StructuralModel();
        var purlin = S("Ue 150 x 60 x 20 x 2,25");
        var rod = S("Redondo 12,70");
        var role = new MemberDesign { Role = MemberRole.Purlin };
        var tie = new MemberDesign { Role = MemberRole.Tie };
        // Duas terças (y = 0 e y = 1,5), cada uma dividida na corrente em x = 2; a corrente vai de uma à outra e segue.
        var a = model.AddNode(1, 0, 0, 5);
        var mid = model.AddNode(2, 2, 0, 5);
        var b = model.AddNode(3, 4, 0, 5);
        var far = model.AddNode(4, 2, 1.5, 5.2);
        var beyond = model.AddNode(5, 2, 3, 5.4);
        model.AddMember(new Member(1, a, mid, purlin, Steel) { Design = role });
        model.AddMember(new Member(2, mid, b, purlin, Steel) { Design = role });
        model.AddMember(new Member(3, model.AddNode(6, 0, 1.5, 5.2), far, purlin, Steel) { Design = role });
        model.AddMember(new Member(4, far, model.AddNode(7, 4, 1.5, 5.2), purlin, Steel) { Design = role });
        model.AddMember(new Member(5, mid, far, rod, Steel) { Design = tie, AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(6, far, beyond, rod, Steel) { Design = tie, AxialLimit = AxialLimit.TensionOnly });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(false, false), new Axial(8)).Connections.OfType<GenericConnection>().ToList();
        var rods = made.Where(c => c.Template == nameof(PurlinTemplates.SagRod)).ToList();
        Assert.Equal(2, rods.Count);
        var end = rods.Single(c => c.Node == 2);
        Assert.Equal(1, end.SupportingMember);
        Assert.Equal(5, end.SupportedMember);
        Assert.Equal([2], end.OtherMembers);
        var hole = Assert.Single(end.Operations.OfType<HoleOperation>());
        Assert.Equal(-1, hole.Part);
        Assert.Equal(0.0127 + 0.0015, hole.Diameter, 6);
        var through = rods.Single(c => c.Node == 4);
        Assert.Equal(new[] { 6, 4 }, through.OtherMembers);

        model.Connections = [.. made];
        var checks = ConnectionChecks.Run(model, new Axial(8));
        Assert.All(checks.Where(r => r.Connection.Node is 2 or 4), r => Assert.True(r.Trail!.Verdict!.Ok, r.Problem));
        Assert.Contains(checks, r => r.Connection.Node == 4 && r.Trail!.All().Count(s => s.Title.StartsWith("Tração na barra", StringComparison.Ordinal)) == 2);
    }

    /// <summary>
    /// X de barra redonda na cobertura: duas tesouras W 250 (x = 0 e x = 6, contínuas no nó do meio), uma terça em cada
    /// linha de nós e as diagonais Ø 12,7 de canto a canto do vão de 6 × 3 m. Cada ponta de diagonal atravessa a alma da
    /// tesoura (furo, arruela e porca), e a verificação é a da corrente com a alma da viga (rosca pela NBR 8800 6.3.3.1;
    /// alma sob a arruela por analogia com a NBR 14762 10.5.3.2, 1,5·t·d_w·f_u/2,00, com t_w = 6,1 mm da W 250 × 25,3).
    /// </summary>
    [Fact]
    public void X_de_barra_redonda_na_cobertura_atravessa_a_alma_da_tesoura()
    {
        var model = new StructuralModel();
        var (rafter, purlin, rod) = (S("W 250 x 25,3"), S("Ue 150 x 60 x 20 x 2,25"), S("Redondo 12,70"));
        var n = new Dictionary<(int, int), Node>();
        var id = 0;
        foreach (var x in new[] { 0, 6 })
        {
            foreach (var y in new[] { 0, 3, 6 })
            {
                n[(x, y)] = model.AddNode(++id, x, y, 6);
            }
        }

        var m = 0;
        foreach (var x in new[] { 0, 6 })
        {
            model.AddMember(new Member(++m, n[(x, 0)], n[(x, 3)], rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
            model.AddMember(new Member(++m, n[(x, 3)], n[(x, 6)], rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        }

        foreach (var y in new[] { 0, 3, 6 })
        {
            model.AddMember(new Member(++m, n[(0, y)], n[(6, y)], purlin, Steel) { Design = new MemberDesign { Role = MemberRole.Purlin } });
        }

        var tie = new MemberDesign { Role = MemberRole.Tie };
        model.AddMember(new Member(++m, n[(0, 0)], n[(6, 3)], rod, Steel) { Design = tie, AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(++m, n[(6, 0)], n[(0, 3)], rod, Steel) { Design = tie, AxialLimit = AxialLimit.TensionOnly });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(false, false), new Axial(8)).Connections.OfType<GenericConnection>().ToList();
        var through = made.Where(c => c.Template == nameof(PurlinTemplates.SagRod)).ToList();
        Assert.Equal(4, through.Count);
        Assert.All(through, c => Assert.Equal(MemberRole.Beam, model.Members.First(x => x.Id == c.SupportingMember).Design!.Role));
        Assert.All(through, c => Assert.Equal(-c.SupportingMember, Assert.Single(c.Operations.OfType<HoleOperation>()).Part));
        // As terças continuam ligadas na tesoura, ao lado das diagonais.
        Assert.Equal(6, made.Count(c => c.Template == nameof(PurlinTemplates.Cleat)));

        model.Connections = [.. made];
        var checks = ConnectionChecks.Run(model, new Axial(8)).Where(r => through.Contains(r.Connection)).ToList();
        Assert.Equal(4, checks.Count);
        Assert.All(checks, r => Assert.True(r.Trail!.Verdict!.Ok, r.Problem));
        var web = checks[0].Trail!.All().Single(s => s.Title == "Rasgamento da alma sob a arruela");
        Assert.Equal(1.5 * 0.0061 * 0.0254 * 400e3 / 2.00, web.Value, 2);
        Assert.StartsWith($"Ligação {checks[0].Connection.Id}: barras redondas na alma da viga", checks[0].Trail!.Title, StringComparison.Ordinal);
    }

    /// <summary>
    /// X de barra redonda na parede lateral: pilares W 310 em x = 0 (alma no plano do pórtico, normal em Y), em y = 0 e
    /// y = 6, de 6 m, com as diagonais Ø 12,7 no plano da parede. No pé e no topo, a barra atravessa a alma do pilar.
    /// </summary>
    [Fact]
    public void X_de_barra_redonda_na_parede_atravessa_a_alma_do_pilar()
    {
        var model = new StructuralModel();
        var (column, rod) = (S("W 310 x 38,7"), S("Redondo 12,70"));
        var (a0, a1, b0, b1) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 6), model.AddNode(3, 0, 6, 0), model.AddNode(4, 0, 6, 6));
        var col = new MemberDesign { Role = MemberRole.Column };
        model.AddMember(new Member(1, a0, a1, column, Steel) { Design = col });
        model.AddMember(new Member(2, b0, b1, column, Steel) { Design = col });
        var tie = new MemberDesign { Role = MemberRole.Tie };
        model.AddMember(new Member(3, a0, b1, rod, Steel) { Design = tie, AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(4, b0, a1, rod, Steel) { Design = tie, AxialLimit = AxialLimit.TensionOnly });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(false, false), new Axial(8)).Connections.OfType<GenericConnection>()
            .Where(c => c.Template == nameof(PurlinTemplates.SagRod)).ToList();
        Assert.Equal(4, made.Count);
        Assert.All(made, c => Assert.Equal(MemberRole.Column, model.Members.First(x => x.Id == c.SupportingMember).Design!.Role));

        // Com placa de base no pé, o furo do pé fica rente à placa: a verificação reprova e pede para subir a barra; no topo, passa.
        model.Connections = [ConnectionDefaults.ColumnBase(model, 10, 1, 1), ConnectionDefaults.ColumnBase(model, 11, 3, 2), .. made];
        var checks = ConnectionChecks.Run(model, new Axial(8)).Where(r => made.Any(c => c.Id == r.Connection.Id)).ToList();
        Assert.Equal(4, checks.Count);
        Assert.All(checks, r => Assert.Equal(r.Connection.Node is 1 or 3, r.Trail!.All().Any(x => x.Id == "ligacao.corrente.pe-do-pilar" && x.Verdict is { Ok: false })));
        Assert.All(checks, r => Assert.Equal(r.Connection.Node is not (1 or 3), r.Trail!.Verdict!.Ok));
    }

    /// <summary>
    /// Pilarete de oitão (W 200, girado 90°) que acaba embaixo da viga do pórtico da ponta (W 410, contínua e inclinada):
    /// chapa de cisalhamento soldada na mesa de baixo da viga e parafusada na alma do pilarete, sem cruzar outra chapa.
    /// </summary>
    [Fact]
    public void Gera_o_topo_do_pilarete_de_oitão_na_viga_contínua()
    {
        var model = new StructuralModel();
        var rafter = S("W 410 x 46,1");
        var top = model.AddNode(2, 5, 0, 6.75);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 6), top, rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(2, top, model.AddNode(3, 10, 0, 7.5), rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(3, model.AddNode(4, 5, 0, 0), top, S("W 200 x 15,0"), Steel) { Design = new MemberDesign { Role = MemberRole.Column }, RollAngle = Math.PI / 2 });
        model.AddSupport(Support.Pinned(model.Nodes.First(n => n.Id == 4)));

        var made = BracingTemplates.Generate(model, new ConnectionPreference(false, false)).Connections;
        var c = Assert.IsType<ShearPlateConnection>(Assert.Single(made));
        Assert.Equal((2, 1, 3), (c.Node, c.SupportingMember, c.SupportedMember));
        model.Connections = [.. made];
        Assert.Empty(ConnectionInterference.Find(model));
        Assert.NotNull(ConnectionChecks.Check(model, c, 10).Trail);

        // Com esforços, a chapa sai dimensionada pela normal que a viga passa ao pilarete, e a verificação atende.
        model.Connections = [];
        var pressed = new Axial(-70);
        model.Connections = BracingTemplates.Generate(model, new ConnectionPreference(false, false), pressed).Connections;
        Assert.True(ConnectionChecks.Run(model, pressed).Single().Trail!.Verdict!.Ok);
    }

    /// <summary>
    /// Cumeeira com as terças em cima: a junta das vigas (mísula na cumeeira) sai mesmo com as terças no nó, e a chapa de
    /// apoio das terças sobe sobre a chapa de extremidade, sem interferência.
    /// </summary>
    [Fact]
    public void Cumeeira_com_terças_ganha_a_junta_das_vigas_sem_interferência()
    {
        var model = new StructuralModel();
        var rafter = S("W 410 x 46,1");
        var purlin = S("Ue 150 x 60 x 20 x 2,25");
        var ridge = model.AddNode(2, 10, 0, 7.5);
        model.AddMember(new Member(1, model.AddNode(1, 5, 0, 6.75), ridge, rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(2, ridge, model.AddNode(3, 15, 0, 6.75), rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var role = new MemberDesign { Role = MemberRole.Purlin };
        model.AddMember(new Member(3, model.AddNode(4, 10, -6, 7.5), ridge, purlin, Steel) { Design = role });
        model.AddMember(new Member(4, ridge, model.AddNode(5, 10, 6, 7.5), purlin, Steel) { Design = role });

        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(false, true)).Connections;
        Assert.Contains(made, c => c is GenericConnection { Template: nameof(ClassicTemplates.ApexHaunch) });
        Assert.Contains(made, c => c is GenericConnection { Template: nameof(PurlinTemplates.Cleat) });
        model.Connections = [.. made];
        Assert.Empty(ConnectionInterference.Find(model));
    }

    /// <summary>
    /// Terça de tubo 100 × 100 sobre a mesa de viga W 410 × 46,1 (b_f = 140 mm): soldada direto, dois filetes ao longo
    /// da largura da mesa (2·0,140 m, dos quais contam 85,4 mm cada), com a resultante da reação.
    /// </summary>
    [Fact]
    public void Terça_de_tubo_sobre_viga_I_sai_soldada_na_mesa()
    {
        var model = new StructuralModel();
        var rafter = S("W 410 x 46,1");
        var tube = S("Tubo 100 x 100 x 4,75");
        var mid = model.AddNode(2, 3, 0, 6);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 6), mid, rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 6), rafter, Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var role = new MemberDesign { Role = MemberRole.Purlin };
        model.AddMember(new Member(3, model.AddNode(4, 3, -6, 6), mid, tube, Steel) { Design = role });
        model.AddMember(new Member(4, mid, model.AddNode(5, 3, 6, 6), tube, Steel) { Design = role });

        var c = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(false, false), new Axial(5)).Connections));
        Assert.Equal(nameof(BracingTemplates.TubePurlin), c.Template);
        var read = BracingTemplates.ReadTubePurlin(model, c)!.Value;
        Assert.Equal(0.140, read.Layout.Contact, 3);
        model.Connections = [c];
        var trail = ConnectionChecks.Run(model, new Axial(5)).Single().Trail!;
        Assert.Contains(trail.All(), s => s.Title == "Solda da terça na mesa");
        // Largura efetiva da mesa sem enrijecedor (EN 1993-1-8:2005, 4.10(2)), à mão: 7,0 + 7·1·11,2 = 85,4 mm dos 140.
        Assert.Equal(0.0854, trail.All().Single(s => s.Id == "ligacao.terca-tubo.largura").Value, 6);
        // Mesa puxada pela sucção (NBR 8800:2024, 5.7.2): 6,25·t_f²·f_y/γ_a1, com t_f = 11,2 mm da W 410 × 46,1.
        var flange = trail.All().Single(s => s.Title == "Flexão local da mesa da viga sob a terça");
        Assert.Equal(6.25 * 0.0112 * 0.0112 * ConnectionMaterials.Steel(Steel).Fy / 1.10, flange.Value, 6);
        Assert.True(trail.Verdict!.Ok);
    }

    /// <summary>
    /// Beiral do exemplo do mezanino: escora de tubo e diagonal da parede na mesma cartela, no pilar que acaba no nó. Os
    /// cantos da cartela na face do pilar vêm das duas diagonais e diferem no último dígito; a envoltória perdia o canto
    /// de baixo e a solda no pilar ficava com 4 mm. A face vai de −81 a +74 mm (155,6 mm).
    /// </summary>
    [Fact]
    public void Cartela_com_escora_e_diagonal_no_beiral_tem_a_solda_inteira_no_pilar()
    {
        var m = new StructuralModel();
        var node = m.AddNode(16, 0, 12, 6);
        m.AddMember(new Member(13, m.AddNode(1, 0, 12, 0), node, S("W 360 x 51,0"), Steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddMember(new Member(15, node, m.AddNode(2, 5, 12, 6.9), S("W 410 x 46,1"), Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(27, node, m.AddNode(4, 0, 18, 6), S("Tubo 100 x 100 x 4,75"), Steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(43, m.AddNode(5, 0, 18, 0), node, S("L 63,50 x 4,76"), Steel) { Design = new MemberDesign { Role = MemberRole.Tie } });

        var c = Assert.Single(BracingTemplates.Generate(m, new ConnectionPreference(false, false), new Axial(30)).Connections.OfType<GenericConnection>());
        Assert.Equal(new[] { 43 }, c.OtherMembers);
        Assert.Equal(0.1556, c.Operations.OfType<WeldOperation>().First().Weld.Length, 4);
        m.Connections = [c];
        // A diagonal puxa 30 kN e a escora devolve a horizontal dela: a alma do pilar não leva nada fora do plano.
        Assert.True(ConnectionChecks.Run(m, new Pair(30, -30 * Math.Sqrt(0.5))).Single().Trail!.Verdict!.Ok);

        // Sem a escora comprimida, a horizontal da diagonal dobra a alma: linhas de escoamento da chapa longitudinal (AISC 360-16,
        // Tabela K1.2), f_y·t_w²/(1 − β)·(2·h_p/h + 4·√(1 − β))/γ_a1, com a alma de 7,2 mm e h = 355 − 2 × 11,6 mm; a força sobe a 45 kN.
        var web = ConnectionChecks.Run(m, new Pair(30, 0)).Single().Trail!.All().Single(s => s.Title == "Escoamento da alma do apoio pela força normal das barras");
        var (h, tp) = (0.355 - 2 * 0.0116, c.Operations.OfType<PlateOperation>().First(o => o.Name == "Cartela").Thickness);
        var x = 1 - tp / h;
        Assert.Equal(250e3 * 0.0072 * 0.0072 / x * (2 * c.Operations.OfType<WeldOperation>().First().Weld.Length / h + 4 * Math.Sqrt(x)) / 1.10, web.Value, 0.5);
        Assert.Equal(45 * Math.Sqrt(0.5) / web.Value, web.Verdict!.Utilization, 1e-3);
    }

    private sealed class Pair(double diagonal, double strut) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU1", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var n = memberId switch { 43 => diagonal, 27 => strut, _ => 0 };
            return [new(0, n, 0, 0, 0, 0, 0), new(1, n, 0, 0, 0, 0, 0)];
        }
    }
}
