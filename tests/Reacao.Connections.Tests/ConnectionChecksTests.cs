using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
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
