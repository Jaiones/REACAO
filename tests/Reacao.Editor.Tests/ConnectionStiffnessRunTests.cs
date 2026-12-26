using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Sem rodar junto com os outros testes: a opção da rigidez é uma só para o processo, e os cálculos deles sairiam sem as molas.</summary>
[CollectionDefinition(nameof(ConnectionStiffnessRunTests), DisableParallelization = true)]
public sealed class ConnectionStiffnessOption;

/// <summary>
/// 8.3, parte 2b: a ligação gravada entra no cálculo da tela como mola. Balanço de IPE 300 com 6 m preso ao HE 200 B por
/// chapa de extremidade rente, carga P na ponta: a mola de rigidez S abre no nó um giro P·L/S, que a viga leva à ponta,
/// e a flecha cresce P·L²/S (Martha, Análise de Estruturas, 2ª ed., cap. 4, ligação elástica). Desligada a opção, o
/// cálculo fica com a ponta rígida que o usuário lançou.
/// </summary>
[Collection(nameof(ConnectionStiffnessRunTests))]
public class ConnectionStiffnessRunTests
{
    private const double P = 10, L = 6;

    private static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.A36.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.European.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        var n2 = model.AddNode(2, L, 0, 3);
        var n3 = model.AddNode(3, 0, 0, 0);
        model.AddMember(new Member(1, n3, n1, Profile("HE 200 B"), steel));
        model.AddMember(new Member(2, n1, n2, Profile("IPE 300"), steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n3));
        model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(n2, Fz: -P)));
        model.Connections = new SteelConnection[]
        {
            new EndPlateConnection(1, 1, 1, 2, SupportFace.ColumnFlange,
                new ConnectionPlate(0.015, 0.150, 0.300, "ASTM A36"),
                new BoltGroup(0.020, "ASTM F3125 A325", 2, 2, 0.150, 0.090, 0.075, 0.030),
                new FilletWeld(0.008, 0.150, 485e3), new FilletWeld(0.005, 0.250, 485e3)),
        };
        return model;
    }

    private static double Tip(bool springs)
    {
        var before = AnalysisRunner.UseConnectionStiffness;
        try
        {
            AnalysisRunner.UseConnectionStiffness = springs;
            var set = AnalysisRunner.Run(ModelBridge.FromModel(Model()), 1, TestContext.Current.CancellationToken);
            Assert.Equal(springs, set.Messages.Any(m => m.Code == "LIGACAO_RIGIDEZ"));
            return ((AnalysisResult)set.States[0].State!).Displacement(2).Uz;
        }
        finally
        {
            AnalysisRunner.UseConnectionStiffness = before;
        }
    }

    [Fact]
    public void Saved_connection_becomes_a_spring_and_the_option_turns_it_off()
    {
        var model = Model();
        var s = ConnectionStiffness.Initial(model, model.Connections[0]).Initial!.Value;
        var rigid = Tip(false);
        Assert.Equal(-P * L * L / s, Tip(true) - rigid, 1e-9);
    }

    /// <summary>
    /// A janela de Ligações compara a ligação do resultado com a do documento para saber se ela mudou depois do cálculo.
    /// Com as molas, a barra dividida e o desaprumo o modelo é copiado três vezes, e a genérica (lista de operações) copiada
    /// nunca é igual à original: o resultado leva as mesmas ligações.
    /// </summary>
    [Fact]
    public void The_result_keeps_the_connections_of_the_document()
    {
        var model = Model();
        model.Connections = [new GenericConnection(1, 1, 1, 2, SupportFace.ColumnFlange, [new CutOperation(1, 2, 0.1)])];
        model.Analysis = model.Analysis with { MemberDivisions = 2, Imperfection = new SwayImperfection(1, 0) };
        var document = ModelBridge.FromModel(model);

        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);

        Assert.True(set.HasResults);
        Assert.Same(document.Connections[0], set.Model!.Connections[0]);
    }
}
