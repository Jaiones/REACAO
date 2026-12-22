using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// I soldado comprimido na fachada: a mesa é do grupo 5 da Tabela F.1 da NBR 8800:2024, cujo (b/t)lim usa k_c (nota a,
/// k_c = 4/√(h/t_w), entre 0,35 e 0,76). Antes a fachada não passava k_c e a verificação do CS caía com ArgumentException.
/// </summary>
public class SteelMemberDesignerWeldedTests
{
    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    [Theory]
    [InlineData("CS 300 x 62")]
    [InlineData("VS 450 x 51")]
    public void Perfil_soldado_comprimido_e_verificado(string designation)
    {
        var profile = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == designation);
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), profile.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial()));

        var result = Assert.Single(new SteelMemberDesigner().Check(model, new Forces([new(0, -100, 0, 0, 0, 0, 0), new(3, -100, 0, 0, 0, 0, 0)])));

        var compression = Assert.Single(result.Checks, c => c.Id.StartsWith("nbr8800.compressao", StringComparison.Ordinal));
        Assert.InRange(compression.Utilization, 1e-3, 1);
    }
}
