using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;
using static Reacao.Connections.Tests.ShedAccessoriesTests;

namespace Reacao.Connections.Tests;

/// <summary>Ligações iguais num grupo só: dimensionadas pela mais solicitada ou pela força mínima (pedido do João, 29/12/2026).</summary>
public class ConnectionGroupsTests
{
    private sealed class Forces(IReadOnlyDictionary<int, SectionForces> at) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var f = at.GetValueOrDefault(memberId, new SectionForces(0, 0, 0, 0, 0, 0, 0));
            return [f with { X = 0 }, f with { X = 3 }];
        }
    }

    private static StructuralModel Columns(int count)
    {
        var model = new StructuralModel();
        for (var i = 1; i <= count; i++)
        {
            var foot = model.AddNode(2 * i - 1, 5 * i, 0, 0);
            model.AddSupport(Support.Fixed(foot));
            model.AddMember(new Member(i, foot, model.AddNode(2 * i, 5 * i, 0, 3), S("W 200 x 26,6"), Steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        }

        return model;
    }

    /// <summary>
    /// Três pilares iguais, um arrancado, um comprimido e um quase sem carga: as três bases saem com o mesmo detalhe, todas
    /// atendem, e a verificação mostra uma conta por grupo, a de maior aproveitamento.
    /// </summary>
    [Fact]
    public void Bases_de_pilares_iguais_saem_com_um_detalhe_que_atende_a_todas()
    {
        var model = Columns(3);
        var forces = new Forces(new Dictionary<int, SectionForces>
        {
            [1] = new(0, 120, 0, 15, 0, 0, 0),
            [2] = new(0, -400, 0, 40, 0, 0, 0),
            [3] = new(0, -10, 0, 1, 0, 0, 0),
        });
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(false, false), forces);
        var bases = made.Connections.OfType<ColumnBaseConnection>().ToList();
        Assert.Equal(3, bases.Count);
        Assert.Single(bases.Select(ConnectionChoices.Detail).Distinct());

        model.Connections = [.. bases];
        var checks = ConnectionChecks.Run(model, forces);
        Assert.All(checks, r => Assert.True(r.Trail!.Verdict!.Ok));
        // A arrancada tem as pendências do chumbador no concreto (cone), que as comprimidas não têm: a conta dela sai à parte.
        var groups = ConnectionGroups.Of(model, checks);
        Assert.Equal([1, 2], groups.Select(g => g.All.Count).Order());
        var group = groups.Single(g => g.All.Count == 2);
        static double Worst(ConnectionCheckResult r) => r.Trail!.All().Where(s => s.Verdict is not null).Max(s => s.Verdict!.Utilization);
        Assert.Equal(group.All.Max(Worst), Worst(group.Governing));
        // Sozinhas, a arrancada e a comprimida pediriam bases diferentes; sem isso o teste não provaria nada.
        var alone = new[] { 1, 2 }.Select(i => ConnectionChoices.Detail(ConnectionGenerator.GeneratePreferred(model.WithConnections([]), new ConnectionPreference(false, false),
            new Forces(new Dictionary<int, SectionForces> { [1] = i == 1 ? new(0, 120, 0, 15, 0, 0, 0) : new(0, -400, 0, 40, 0, 0, 0) })).Connections.OfType<ColumnBaseConnection>().First())).Distinct();
        Assert.Equal(2, alone.Count());
    }

    /// <summary>Outro bloco (f_ck) é outra conta: a base sai do grupo.</summary>
    [Fact]
    public void Base_sobre_outro_concreto_fica_em_outro_grupo()
    {
        var model = Columns(2);
        var forces = new Forces(new Dictionary<int, SectionForces> { [1] = new(0, -200, 0, 10, 0, 0, 0), [2] = new(0, -200, 0, 10, 0, 0, 0) });
        var bases = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(false, false), forces).Connections.OfType<ColumnBaseConnection>().ToList();
        var b = bases[1];
        model.Connections = [bases[0], new ColumnBaseConnection(b.Id, b.Node, b.SupportedMember, b.Type, b.Anchors, b.AnchorDiameter, b.A1, b.A2, b.PlateThickness, b.PlateSteel, b.AnchorSteel, b.Fck + 5000, b.ConcreteAreaRatio) { AnchorArm = b.AnchorArm, ShearLug = b.ShearLug }];
        Assert.Equal(2, ConnectionGroups.Of(model, ConnectionChecks.Run(model, forces)).Count);
    }

    [Fact]
    public void Numeros_das_ligacoes_saem_abreviados() =>
        Assert.Equal("3, 5 a 8, 12, 13", ConnectionGroups.Ids([12, 5, 3, 6, 7, 8, 13]));
}
