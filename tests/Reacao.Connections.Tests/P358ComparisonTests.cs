using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Comparação com os exemplos resolvidos do SCI P358 (Joints in Steel Construction: Simple Joints to Eurocode 3, 2014).
/// Só a parte que não depende da norma é fixada aqui; as resistências seguem a NBR 8800 e as diferenças, com a causa,
/// estão em docs/benchmarks.md ("Ligações simples: SCI P358").
/// </summary>
public sealed class P358ComparisonTests
{
    [Fact]
    public void Chapa_de_cisalhamento_do_exemplo_1_da_a_forca_no_parafuso_da_formula_do_P358()
    {
        // SCI P358, exemplo 1 de chapa de cisalhamento (viga 406 × 178 × 74 UKB, p. 140): uma linha de 4 parafusos M20,
        // p = 70 mm, z = 50 mm da face do apoio, V = 200 kN. A força no parafuso mais solicitado pela fórmula do P358 é
        // V·√((1 + α·n)² + (β·n)²)/n, com α = 0 e β = 6z/(n(n + 1)p): o mesmo método elástico do Reação.
        var c = new ShearPlateConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionPlate(0.010, 0.100, 0.290, "MR250"),
            new BoltGroup(0.020, "ISO 4016 classe 8.8", 4, 1, 0.070, 0, 0.040, 0.050), new FilletWeld(0.008, 0.290, 485e3));

        var force = ShearPlateDesign.Check(c, 0.0095, "MR250", 200).Steps.Single(s => s.Title == "Força no parafuso mais solicitado").Value;

        const int n = 4;
        var beta = 6 * 50.0 / (n * (n + 1) * 70.0);
        Assert.Equal(200 * Math.Sqrt(1 + Math.Pow(beta * n, 2)) / n, force, 6);
    }
}
