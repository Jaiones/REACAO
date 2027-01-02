using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Ponto de entrada no nível do modelo: o pórtico do problema 9.10.2 de Pfeil (8. ed.), viga VS 450 × 51 apoiada na
/// mesa do pilar CS 300 × 62, com a cortante tirada dos esforços de cálculo. O resultado tem de ser o mesmo da
/// chamada direta de <see cref="DoubleAngleDesign"/>.
/// </summary>
public class ConnectionChecksTests
{
    private static (StructuralModel Model, DoubleAngleConnection Connection) Model(int beamStart = 1)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        var n2 = model.AddNode(2, 6, 0, 3);
        var n3 = model.AddNode(3, 0, 0, 0);
        model.AddMember(new Member(1, n3, n1, Profile("CS 300 x 62"), steel));
        model.AddMember(beamStart == 1 ? new Member(2, n1, n2, Profile("VS 450 x 51"), steel) : new Member(2, n2, n1, Profile("VS 450 x 51"), steel));
        var bolts = new BoltGroup(0.015875, "ASTM F3125 A325", 3, 1, 0.050, 0, 0.050, 0.032, ThreadsInShearPlane: false);
        var c = new DoubleAngleConnection(7, 1, 1, 2, SupportFace.ColumnFlange, new AngleCleat(0.076, 0.076, 0.008, 0.200, "ASTM A36"), bolts, bolts);
        model.Connections = new SteelConnection[] { c };
        return (model, c);
    }

    private sealed class Forces(int beamStart) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } =
            new[] { new DesignCombination("ELU1", true), new DesignCombination("ELU2", true), new DesignCombination("ELS", false) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            // Cortante de 210 kN na ponta do nó 1 na ELU2, 150 kN na ELU1; o ELS (maior) não entra.
            var v = combination switch { "ELU1" => 150.0, "ELU2" => -210.0, _ => 400.0 };
            var atNode = new SectionForces(beamStart == 1 ? 0 : 6, 0, 0, v, 0, 0, 0);
            var other = new SectionForces(beamStart == 1 ? 6 : 0, 0, 0, 10, 0, 0, 0);
            return beamStart == 1 ? new[] { atNode, other } : new[] { other, atNode };
        }
    }

    private sealed class Normal(double beam, double other, double column = 0, double moment = 0) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            if (memberId == 1)
            {
                return [new(0, column, 0, 0, 0, 0, 0), new(3, column, 0, 0, 0, moment, 0)];
            }

            var n = memberId switch { 2 => beam, 3 => other, _ => 0 };
            return [new(0, n, 0, 50, 0, 0, 0), new(6, n, 0, 50, 0, 0, 0)];
        }
    }

    /// <summary>
    /// Viga na alma do pilar CS 300 × 62 (t_w = 8 mm, h = 281 mm) com chapa de 9,5 × 200 mm: linhas de escoamento da alma
    /// (AISC 360-16, Tabela K1.2, chapa longitudinal). À mão: 250·8²/0,966·(2·200/281 + 4·√0,966)/1,1 = 80,6 kN.
    /// </summary>
    /// <remarks>
    /// Com o pilar comprimido, a mesma tabela reduz por Q_f = √(1 − U²): N = −993,75 kN em A = 79,5 cm² são 125 MPa, U = 0,5 e
    /// Q_f = 0,866. Tração não reduz.
    /// </remarks>
    [Theory]
    [InlineData(60, 0, 60)]
    [InlineData(-100, 0, 100)]
    [InlineData(100, 90, 10)] // a viga do outro lado puxa de volta
    [InlineData(100, -30, 130)]
    [InlineData(60, 0, 60, -0.5, 0, 0.866)]
    [InlineData(60, 0, 60, 0.5, 0, 1)]
    [InlineData(60, 0, 60, 0, 0.6, 0.8)] // momento do eixo forte com 0,6·f_y na borda da alma
    public void Forca_normal_da_viga_na_alma_do_pilar(double beam, double other, double net, double axial = 0, double bending = 0, double qf = 1)
    {
        var (source, _) = Model();
        var (column, girder) = (source.GetMember(1), source.GetMember(2));
        var model = new StructuralModel();
        var (top, a, b, foot) = (model.AddNode(1, 0, 0, 3), model.AddNode(2, 0, 6, 3), model.AddNode(3, 0, -6, 3), model.AddNode(4, 0, 0, 0));
        var post = model.AddMember(new Member(1, foot, top, column.Section, column.Material));
        model.AddMember(new Member(2, top, a, girder.Section, girder.Material));
        model.AddMember(new Member(3, top, b, girder.Section, girder.Material));
        Assert.Equal(SupportFace.ColumnWeb, ConnectionGenerator.FaceAt(post, model.GetMember(2), 1));
        var (n, m) = (axial * 250e3 * post.Section.Area, bending * 250e3 * Math.Max(post.Section.InertiaY, post.Section.InertiaZ) / (0.281 / 2));
        SteelConnection Plate(SupportFace face) => new ShearPlateConnection(7, 1, 1, 2, face, new ConnectionPlate(0.0095, 0.090, 0.200, "MR250"),
            new BoltGroup(0.016, "ASTM F3125 A325", 3, 1, 0.060, 0, 0.040, 0.035), new FilletWeld(0.007, 0.200, 485e3));
        CalcStep? Web(SupportFace face)
        {
            model.Connections = [Plate(face)];
            return Assert.Single(ConnectionChecks.Run(model, new Normal(beam, other, n, m))).Trail!.Find("ligacao.chapa-cisalhamento.alma-do-apoio");
        }

        var step = Web(SupportFace.ColumnWeb)!;
        Assert.Equal(80.6 * qf, step.Value, 0.2);
        Assert.Equal(net / step.Value, step.Verdict!.Utilization, 1e-6);
        Assert.Null(Web(SupportFace.ColumnFlange));
    }

    private sealed class NoResults : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELS", false) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => [];
    }

    [Fact]
    public void Sem_combinacao_ultima_com_resultado_a_ligacao_nao_atende_com_esforco_zero()
    {
        // Análise parada num mecanismo: nenhuma combinação última. A ligação sai com o problema, sem trilha de "atende".
        var (model, _) = Model();
        var r = Assert.Single(ConnectionChecks.Run(model, new NoResults()));
        Assert.Null(r.Trail);
        Assert.Contains("rode a análise", r.Problem);
    }

    private sealed class OutOfTheResult : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => [];
    }

    [Fact]
    public void Barra_fora_do_resultado_deixa_a_ligacao_nao_verificada()
    {
        // Há combinação última, mas a viga não está nela (barra lançada depois do cálculo): antes saía "atende" com V = 0.
        var (model, _) = Model();
        var r = Assert.Single(ConnectionChecks.Run(model, new OutOfTheResult()));
        Assert.Null(r.Trail);
        Assert.Contains("barra 2", r.Problem);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Cortante_da_combinacao_ultima_e_espessuras_do_catalogo(int beamStart)
    {
        var (model, c) = Model(beamStart);
        var r = Assert.Single(ConnectionChecks.Run(model, new Forces(beamStart)));
        Assert.Null(r.Problem);
        Assert.Equal("ELU2", r.Combination);
        Assert.Equal(210, r.Shear, 1e-12);

        // VS 450 × 51: t_w = 6,3 mm; CS 300 × 62: t_f = 9,5 mm (ABNT NBR 5884:2013, Tabelas B.1 e B.3).
        var direct = DoubleAngleDesign.Check(c, 0.0063, "MR250", 0.0095, "MR250", 210);
        Assert.Equal(direct.Verdict, r.Trail!.Verdict);
    }

    [Fact]
    public void Sem_perfil_de_catalogo_diz_por_que()
    {
        var (model, c) = Model();
        var beam = model.Members.Single(m => m.Id == 2);
        var column = model.Members.Single(m => m.Id == 1);
        var plain = new StructuralModel();
        var a = plain.AddNode(1, 0, 0, 3);
        var b = plain.AddNode(2, 6, 0, 3);
        var d = plain.AddNode(3, 0, 0, 0);
        plain.AddMember(new Member(1, d, a, column.Section, beam.Material));
        plain.AddMember(new Member(2, a, b, beam.Section with { Profile = null }, beam.Material));
        var (trail, problem) = ConnectionChecks.Check(plain, c, 100);
        Assert.Null(trail);
        Assert.Contains("barra 2", problem);
    }

    [Fact]
    public void Chapa_de_cisalhamento_e_de_extremidade_tambem_sao_verificadas()
    {
        var (model, _) = Model();
        var bolts = new BoltGroup(0.016, "ASTM F3125 A325", 3, 1, 0.070, 0, 0.040, 0.040);
        var weld = new FilletWeld(0.006, 0.22, 485e3);
        var shear = new ShearPlateConnection(8, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionPlate(0.010, 0.10, 0.22, "MR250"), bolts, weld);
        var end = new EndPlateConnection(9, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionPlate(0.010, 0.18, 0.24, "MR250"),
            bolts with { Columns = 2, Gauge = 0.100 }, weld, weld);
        foreach (SteelConnection c in new SteelConnection[] { shear, end })
        {
            var (trail, problem) = ConnectionChecks.Check(model, c, 100);
            Assert.Null(problem);
            Assert.NotNull(trail!.Verdict);
        }

        Assert.Equal(ShearPlateDesign.Check(shear, 0.0063, "MR250", 100).Verdict, ConnectionChecks.Check(model, shear, 100).Trail!.Verdict);
        Assert.Equal(EndPlateDesign.Check(end, 0.0063, "MR250", 0.0095, "MR250", 100).Verdict, ConnectionChecks.Check(model, end, 100).Trail!.Verdict);
    }

    private sealed class End(int member, double n, double v, double m = 0) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == member ? [new(0, n, 0, v, 0, m, 0), new(6, n, 0, v, 0, m, 0)] : [];
    }

    // Soma dos aproveitamentos: o maior sozinho pode ser um limite construtivo, que não lê a força.
    private static double Use(CalcStep trail) => trail.All().Where(x => x.Verdict is not null).Sum(x => x.Verdict!.Utilization);

    private static bool Noted(CalcStep trail) => trail.All().Any(x => x.Id.StartsWith("ligacao.forca-minima", StringComparison.Ordinal));

    /// <summary>
    /// NBR 8800:2024, 6.1.5.2: ligação com força abaixo de 45 kN se dimensiona para 45 kN. Com V = 20 kN o aproveitamento é o
    /// de V = 45 kN; de 45 kN em diante, e na terça, a regra não entra.
    /// </summary>
    [Fact]
    public void Viga_com_forca_pequena_se_verifica_para_45_kN()
    {
        var (model, _) = Model();
        var bolts = new BoltGroup(0.019, "ASTM F3125 A325", 3, 1, 0.070, 0, 0.040, 0.040);
        model.Connections = [new ShearPlateConnection(8, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionPlate(0.010, 0.10, 0.22, "MR250"), bolts, new FilletWeld(0.008, 0.22, 485e3))];
        CalcStep Trail(double v) => Assert.Single(ConnectionChecks.Run(model, new End(2, 0, v))).Trail!;
        Assert.Equal(Use(Trail(45)), Use(Trail(20)), 1e-9);
        Assert.True(Noted(Trail(20)));
        Assert.False(Noted(Trail(45)));

        var beam = model.GetMember(2);
        model.ReplaceMember(new Member(2, beam.Start, beam.End, beam.Section, beam.Material) { Design = new MemberDesign { Role = MemberRole.Purlin } });
        Assert.False(Noted(Trail(20)));
        Assert.True(Use(Trail(20)) < Use(Trail(45)));
    }

    /// <summary>
    /// 6.1.5.2 na emenda: a normal de 20 kN sobe a 45; com momento, a força das mesas M/d entra na conta (M = 30 kN·m passa dos
    /// 45 kN) e nada sobe.
    /// </summary>
    [Fact]
    public void Emenda_com_forca_pequena_se_verifica_para_45_kN()
    {
        var model = ConnectionGeneratorTests.Model();
        model.Connections = [ConnectionDefaults.Splice(model, 1, 4, 4, 5)];
        CalcStep Trail(double n, double m) => Assert.Single(ConnectionChecks.Run(model, new End(4, n, 0, m))).Trail!;
        Assert.Equal(Use(Trail(45, 0)), Use(Trail(20, 0)), 1e-9);
        Assert.True(Noted(Trail(20, 0)));
        Assert.False(Noted(Trail(20, 30)));
    }

    /// <summary>
    /// 6.1.5.2 na diagonal: a cartela gerada para 20 kN é a gerada para 45 kN e atende. O aviso cita o item
    /// da norma e não muda o veredito.
    /// </summary>
    [Fact]
    public void Diagonal_com_forca_pequena_se_dimensiona_para_45_kN()
    {
        var angle = ProfileCatalogs.FindAll("L 63,50 x 6,35").First().ToCoreSection();
        (StructuralModel Model, CalcStep Trail) Made(double n)
        {
            var model = BracingDesignTests.Frame(angle);
            var forces = new End(3, n, 0);
            model.Connections = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.Where(c => c.SupportedMember == 3).Take(1).ToList();
            return (model, Assert.Single(ConnectionChecks.Run(model, forces)).Trail!);
        }

        var (_, trail) = Made(20);
        Assert.True(trail.Verdict!.Ok);
        Assert.True(Noted(trail));
        Assert.Equal(Use(Made(45).Trail), Use(trail), 1e-9);
        Assert.Contains(trail.All(), x => x.Id == "ligacao.forca-minima.3.aviso" && x.Verdict is null && x.Comment!.Contains("6.1.5.2", StringComparison.Ordinal));
    }

    /// <summary>
    /// NBR 8800:2024, 6.1.5.2, na ligação que só se verifica pelos elementos finitos: o assento com V = 20 kN dá o mesmo
    /// aproveitamento que com V = 45 kN, com o aviso. Na rígida, a força das mesas (M/d) conta: com M = 60 kN·m ela passa de
    /// 45 kN e nada sobe.
    /// </summary>
    [Fact]
    public void Ligacao_so_da_malha_tambem_leva_a_forca_minima()
    {
        var (model, _) = Model();
        model.Connections = [ClassicTemplates.SeatedAngle(model, 1, 1, 1, 2)];
        CalcStep Trail(double v, double m = 0) => Assert.Single(ConnectionChecks.Run(model, new End(2, 0, v, m))).Trail!;
        var (small, limit, large) = (Trail(20), Trail(45), Trail(60));
        Assert.Equal(Use(limit), Use(small), 6);
        Assert.True(Use(large) > 1.2 * Use(limit));
        Assert.True(Noted(small) && !Noted(limit));

        model.Connections = [ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange)];
        Assert.False(Noted(Trail(20, 60)));
        Assert.True(Noted(Trail(20, 2)));
    }

    private sealed class Small(double n, double flat) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == 2 ? new[] { new SectionForces(0, n, flat, 20, 0, 0, 0), new SectionForces(6, n, flat, -20, 0, 0, 0) } : [];
    }

    [Fact]
    public void Chapa_de_cisalhamento_le_N_e_manda_a_cortante_fora_do_plano_aos_elementos_finitos()
    {
        var (model, _) = Model();
        var bolts = new BoltGroup(0.016, "ASTM F3125 A325", 3, 1, 0.070, 0, 0.040, 0.040);
        var shear = new ShearPlateConnection(8, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionPlate(0.010, 0.10, 0.22, "MR250"), bolts, new FilletWeld(0.008, 0.22, 485e3));
        model.Connections = new SteelConnection[] { shear };

        // N = 10 kN: a forma fechada lê (passo da chapa à tração) e nada fica "não verificado".
        var axial = Assert.Single(ConnectionChecks.Run(model, new Small(10, 0))).Trail!;
        Assert.Contains(axial.All(), x => x.Title == "Chapa à força normal");
        Assert.DoesNotContain(axial.All(), x => x.Id.StartsWith("ligacao.nao-verificado", StringComparison.Ordinal));
        Assert.True(axial.Verdict!.Ok, string.Join("; ", axial.All().Where(x => x.Verdict is { Ok: false } && x.Steps.Count == 0).Select(x => $"{x.Title} {x.Verdict!.Utilization:F2}")));

        // Cortante de 2 kN no plano das mesas (mais de 5% de V = 20 kN): a ligação vai como genérica aos elementos finitos nessa combinação.
        var flat = Assert.Single(ConnectionChecks.Run(model, new Small(0, 2))).Trail!;
        var fem = Assert.Single(flat.All(), x => x.Id == "ligacao.nao-verificado");
        Assert.NotEmpty(fem.Steps);
        Assert.True(fem.Verdict!.Ok, string.Join("; ", fem.Steps.Where(x => !x.Verdict!.Ok).Select(x => $"{x.Title} {x.Value:F2}")));
        Assert.True(flat.Verdict!.Ok);
    }
}
