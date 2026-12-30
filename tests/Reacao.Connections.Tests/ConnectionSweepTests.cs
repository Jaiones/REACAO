using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

public sealed class ConnectionSweepTests
{
    private sealed class One(int component, double value) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var v = new double[6];
            v[component] = value;
            var f = new SectionForces(0, v[0], v[1], v[2], v[3], v[4], v[5]);
            return new[] { f, f with { X = 3 } };
        }
    }

    private static readonly string[] Names = { "N", "Vy", "Vz", "T", "My", "Mz" };

    /// <summary>
    /// Pedido do coordenador (22/12), depois dos achados da ponte OpenSees: cada tipo de ligação com cada um dos seis
    /// esforços na ponta, um por vez. A verificação do modelo não pode dizer "atende" sem ler o esforço: ou reprova, ou
    /// diz por que não verificou, ou o aproveitamento muda quando o esforço dobra (soma dos aproveitamentos da trilha).
    /// </summary>
    [Theory]
    [InlineData("chapa de cisalhamento")]
    [InlineData("cantoneira dupla")]
    [InlineData("chapa de extremidade")]
    [InlineData("emenda")]
    [InlineData("base")]
    [InlineData("chapa estendida")]
    public void Nenhum_esforco_passa_calado(string kind)
    {
        (StructuralModel, SteelConnection) Make()
        {
            var m = ConnectionGeneratorTests.Model();
            SteelConnection c = kind switch
            {
                "chapa de cisalhamento" => ConnectionDefaults.ShearPlate(m, 1, 1, 1, 2),
                "cantoneira dupla" => ConnectionDefaults.DoubleAngle(m, 1, 1, 1, 2),
                "chapa de extremidade" => ConnectionDefaults.EndPlate(m, 1, 1, 1, 2),
                "emenda" => ConnectionDefaults.Splice(m, 1, 4, 4, 5),
                "base" => ConnectionDefaults.ColumnBase(m, 1, 10, 1),
                _ => ClassicTemplates.ExtendedEndPlate(m, 1, 1, 1, 2, SupportFace.ColumnFlange),
            };
            m.Connections = new[] { c };
            return (m, c);
        }

        var silent = new List<string>();
        for (var k = 0; k < 6; k++)
        {
            var (model, _) = Make();
            var load = k < 3 ? 46.0 : 5.0; // acima da força mínima de 45 kN (NBR 8800, 6.1.5.2)
            var once = ConnectionChecks.Run(model, new One(k, load)).Single();
            var twice = ConnectionChecks.Run(model, new One(k, 2 * load)).Single();
            if (once.Problem is not null || !once.Trail!.Verdict!.Ok)
            {
                continue;
            }

            static double Sum(ConnectionCheckResult r) => r.Trail!.All().Where(x => x.Verdict is not null && x != r.Trail).Sum(x => x.Verdict!.Utilization);
            if (twice.Problem is null && Math.Abs(Sum(twice) - Sum(once)) < 1e-6)
            {
                silent.Add($"{Names[k]} ({once.Trail.Verdict.Utilization:F2})");
            }
        }

        Assert.True(silent.Count == 0, $"{kind}: atende sem ler {string.Join(", ", silent)}");
    }
}
