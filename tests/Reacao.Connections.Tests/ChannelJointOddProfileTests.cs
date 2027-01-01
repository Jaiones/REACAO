using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Nó soldado de U com uma diagonal cujo perfil não se acha no catálogo (perfil trocado, ou perfil do usuário fora do alcance,
/// como na aba Ligações do galpão IBLab da v1.0, que caía inteira com NullReferenceException). A ligação sai não verificada,
/// com o motivo, e as outras seguem.
/// </summary>
public class ChannelJointOddProfileTests
{
    private sealed class Forces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, 10, 0, 0, 0, 0, 0), new SectionForces(1, 10, 0, 0, 0, 0, 0)];
    }

    [Fact]
    public void Diagonal_sem_perfil_de_catalogo_vira_problema_e_nao_derruba_a_verificacao()
    {
        var model = ChannelTrussTests.Truss();
        var forces = new Forces();
        model.Connections = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections;
        var joint = model.Connections.OfType<GenericConnection>().Single(c => c.Template == nameof(BracingTemplates.ChannelJoint));
        var old = model.GetMember(3);
        model.RemoveMember(old.Id);
        model.AddMember(new Member(3, old.Start, old.End, new Section("Tubo do usuário", 0.0005, 1e-6, 1e-6, 1e-7), old.Material) { Design = old.Design });

        var result = ConnectionChecks.Run(model, forces).Single(r => r.Connection == joint);

        Assert.Null(result.Trail);
        Assert.Contains("barra 3 (Tubo do usuário)", result.Problem, StringComparison.Ordinal);
    }
}
