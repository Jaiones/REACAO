using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Esforços automáticos da ligação, com os filtros de combinações.</summary>
public class ConnectionForcesTests
{
    private static (StructuralModel Model, SteelConnection Connection) Model()
    {
        var model = new StructuralModel();
        var steel = new Material("aço", 2e8);
        var section = new Section("s", 0.006, 1e-4, 1e-5, 1e-7);
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, section, steel)); // pilar termina no nó: ponta final
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), section, steel)); // viga começa no nó: ponta inicial
        var bolts = new BoltGroup(0.016, "ASTM F3125 A325", 3, 1, 0.07, 0, 0.035, 0.035);
        var c = new ShearPlateConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionPlate(0.0095, 0.09, 0.21, "ASTM A36"), bolts, new FilletWeld(0.006, 0.21, 485e3));
        return (model, c);
    }

    private sealed class Forces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[]
        {
            new DesignCombination("C1", true), new DesignCombination("C2", true), new DesignCombination("C3", true),
            new DesignCombination("C4", true), new DesignCombination("ELS", false),
        };

        // Na viga, só V_z muda: 100, −50, 90, 10; o resto é zero (C1 é o máximo, C2 o mínimo).
        // No pilar, só N: −300, −100, −290, −10.
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var i = combination switch { "C1" => 0, "C2" => 1, "C3" => 2, "C4" => 3, _ => -1 };
            if (i < 0)
            {
                return new[] { new SectionForces(0, 999, 0, 0, 0, 0, 0), new SectionForces(6, 999, 0, 0, 0, 0, 0) };
            }

            var v = new[] { 100.0, -50, 90, 10 }[i];
            var n = new[] { -300.0, -100, -290, -10 }[i];
            var near = memberId == 2 ? new SectionForces(0, 0, 0, v, 0, 0, 0) : new SectionForces(3, n, 0, 0, 0, 0, 0);
            var far = new SectionForces(memberId == 2 ? 6 : 0, 7, 7, 7, 7, 7, 7);
            return memberId == 2 ? new[] { near, far } : new[] { far, near };
        }
    }

    [Fact]
    public void Todas_as_combinacoes_ultimas_na_ponta_do_no()
    {
        var (model, c) = Model();
        var all = ConnectionForces.At(model, new Forces(), c, ForceFilter.All);
        Assert.Equal(8, all.Count);
        Assert.DoesNotContain(all, e => e.Combination == "ELS");
        Assert.Equal(new[] { -300.0, -100, -290, -10 }, all.Where(e => e.Member == 1).Select(e => e.Forces.N));
        Assert.Equal(new[] { 100.0, -50, 90, 10 }, all.Where(e => e.Member == 2).Select(e => e.Forces.Vz));
    }

    [Fact]
    public void Extremos_ficam_com_o_maximo_e_o_minimo_de_cada_esforco()
    {
        var (model, c) = Model();
        var beam = ConnectionForces.At(model, new Forces(), c).Where(e => e.Member == 2).Select(e => e.Combination).ToList();

        // V_z: C1 (máx) e C2 (mín). Os outros esforços são todos zero e ficam com a primeira combinação (C1).
        Assert.Equal(new[] { "C1", "C2" }, beam);
    }

    [Fact]
    public void Fracao_fica_com_as_combinacoes_perto_do_maior()
    {
        var (model, c) = Model();
        var column = ConnectionForces.At(model, new Forces(), c, ForceFilter.Fraction, 0.9).Where(e => e.Member == 1).Select(e => e.Combination);
        Assert.Equal(new[] { "C1", "C3" }, column);
        Assert.Throws<ArgumentOutOfRangeException>(() => ConnectionForces.At(model, new Forces(), c, ForceFilter.Fraction, 1.5));
    }

    [Fact]
    public void Valor_minimo_tira_os_esforcos_pequenos()
    {
        var (model, c) = Model();

        // Extremos: com mínimo de 1, os esforços nulos da viga não escolhem combinação; V_z dá C1 e C2 do mesmo jeito.
        var beam = ConnectionForces.At(model, new Forces(), c, minimum: 1).Where(e => e.Member == 2).Select(e => e.Combination);
        Assert.Equal(new[] { "C1", "C2" }, beam);

        // Fração de 0 com mínimo de 60: no pilar, só |N| ≥ 60 (C1, C2, C3); na viga, só |V_z| ≥ 60 (C1, C3).
        var all = ConnectionForces.At(model, new Forces(), c, ForceFilter.Fraction, 0, minimum: 60);
        Assert.Equal(new[] { "C1", "C2", "C3" }, all.Where(e => e.Member == 1).Select(e => e.Combination));
        Assert.Equal(new[] { "C1", "C3" }, all.Where(e => e.Member == 2).Select(e => e.Combination));

        // Mínimo acima de tudo: nenhuma combinação.
        Assert.Empty(ConnectionForces.At(model, new Forces(), c, minimum: 1000));
        Assert.Throws<ArgumentOutOfRangeException>(() => ConnectionForces.At(model, new Forces(), c, minimum: -1));
    }
}
