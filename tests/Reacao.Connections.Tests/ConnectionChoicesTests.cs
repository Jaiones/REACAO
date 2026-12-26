using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Escolha da ligação por nó: os tipos que atendem vêm do mais leve ao mais pesado, os recusados com o motivo (a rígida
/// na ponta articulada nem é verificada, ADR 0166), e o escolhido vai aos encontros iguais.
/// </summary>
public class ConnectionChoicesTests
{
    private sealed class Forces(double v) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, 0, 0, v, 0, 0, 0), new SectionForces(6, 0, 0, v, 0, 0, 0) };
    }

    private static StructuralModel TwoFrames(bool rigid = false)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        for (var i = 0; i < 2; i++)
        {
            var top = model.AddNode(10 * i + 1, 0, 5 * i, 3);
            model.AddMember(new Member(10 * i + 1, model.AddNode(10 * i + 2, 0, 5 * i, 0), top, P("CS 300 x 62"), steel));
            model.AddMember(new Member(10 * i + 2, top, model.AddNode(10 * i + 3, 6, 5 * i, 3), P("VS 450 x 51"), steel) { ConnectionAtStart = rigid ? EndConnection.Rigid : EndConnection.Pinned });
        }

        return model;
    }

    [Fact]
    public void Atendem_do_mais_leve_ao_mais_pesado_e_recusados_dizem_por_que()
    {
        var model = TwoFrames();
        var j = new Junction(1, 1, 2, SupportFace.ColumnFlange);

        var ranked = ConnectionChoices.Rank(model, new Forces(80), j);

        var ok = ranked.TakeWhile(r => r.Ok).ToList();
        Assert.NotEmpty(ok);
        Assert.Equal(ok.Select(r => r.Mass).Order(), ok.Select(r => r.Mass));
        Assert.All(ranked.Skip(ok.Count), r => Assert.False(string.IsNullOrEmpty(r.Reason)));
        Assert.Contains(ranked, r => r.Name == "ExtendedEndPlate" && r.Reason!.Contains("articulada", StringComparison.Ordinal));
        // Assento e tê só têm a malha: ficam fora da escolha rápida enquanto um tipo de conta fechada atende.
        Assert.Contains(ranked, r => r.Name == "SeatedAngle" && r.Reason!.StartsWith("só pelos elementos finitos", StringComparison.Ordinal));
        Assert.Empty(model.Connections);

        // O escolhido vai ao outro pórtico, igual a este.
        var alike = Assert.Single(ConnectionChoices.Alike(model, j));
        Assert.Equal(new Junction(11, 11, 12, SupportFace.ColumnFlange), alike);
        var copy = Assert.Single(ConnectionChoices.CopyTo(model, ok[0].Name, [alike]));
        Assert.Equal((11, 12), (copy.Node, copy.SupportedMember));
    }

    private sealed class MomentForces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, 0, 0, 60, 0, 0, -90), new SectionForces(6, 0, 0, 60, 0, 0, 90) };
    }

    /// <summary>
    /// Escolha rápida: a chapa estendida vai só pela conta fechada (método dos componentes, o mesmo passo que a
    /// verificação completa traz junto dos elementos finitos), sem a malha.
    /// </summary>
    [Fact]
    public void Escolha_rapida_usa_a_conta_fechada_da_chapa_estendida()
    {
        var model = TwoFrames(rigid: true);
        var j = new Junction(1, 1, 2, SupportFace.ColumnFlange);
        model.Connections = [.. ConnectionChoices.CopyTo(model, "ExtendedEndPlate", [j])];

        var quick = Assert.Single(ConnectionChecks.Run(model, new MomentForces(), closedFormFirst: true));
        Assert.Equal("ligacao.conta-fechada", quick.Trail!.Id);
        Assert.DoesNotContain(quick.Trail.All(), s => s.Id.StartsWith("ligacao.mef", StringComparison.Ordinal));
        var norm = EndPlateMomentDesign.Governing(model, new MomentForces(), (GenericConnection)model.Connections[0])!;
        Assert.Equal(norm.Verdict!.Utilization, quick.Trail.Steps[0].Verdict!.Utilization, 9);
    }

    private sealed class AxialForces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        // Pilares (1 e 11) comprimidos; vigas com a cortante de 80 kN.
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => memberId % 10 == 1
            ? new[] { new SectionForces(0, -150, 0, 0, 0, 0, 0), new SectionForces(3, -150, 0, 0, 0, 0, 0) }
            : new[] { new SectionForces(0, 0, 0, 80, 0, 0, 0), new SectionForces(6, 0, 0, 80, 0, 0, 0) };
    }

    /// <summary>O projeto inteiro: o tipo mais leve em cada encontro e a base pré-dimensionada em cada apoio, sem gravar.</summary>
    [Fact]
    public void Proposta_liga_encontros_e_bases_sem_gravar()
    {
        var model = TwoFrames();
        foreach (var n in model.Nodes.Where(n => n.Z == 0).ToList())
            model.AddSupport(Support.Pinned(n));

        var forces = new AxialForces();
        var p = ConnectionChoices.Propose(model, forces);

        Assert.Empty(model.Connections);
        Assert.True(p.Unresolved.Count == 0, string.Join(" | ", p.Unresolved));
        Assert.Equal(2, p.Connections.Count(c => c is ColumnBaseConnection));
        Assert.Equal(2, p.Connections.Count(c => c is not ColumnBaseConnection));
        Assert.Equal([1, 2, 3, 4], p.Connections.Select(c => c.Id).Order());
        model.Connections = [.. p.Connections];
        Assert.All(ConnectionChecks.Run(model, forces), r => Assert.True(r.Problem is null && r.Trail!.Verdict!.Ok, r.Problem));
    }
}
