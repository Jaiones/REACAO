using System.Globalization;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Força mínima da ligação (NBR 8800:2024, 6.1.5.2): abaixo de 45 kN a força de cálculo sobe a 45 kN,
/// na direção e no sentido da atuante. O momento fica o da análise. Fora, pela norma: terça, travessa de fechamento e tirante
/// de barra redonda.
/// </summary>
public static class MinimumForce
{
    /// <summary>Força mínima (kN).</summary>
    public const double Value = 45;

    // Abaixo disto a força é ruído do cálculo, sem direção definida.
    internal const double Noise = 0.01;

    /// <summary>A regra vale para a ligação desta barra.</summary>
    public static bool Applies(StructuralModel model, Member m)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(m);
        return m.Design?.Role != MemberRole.Purlin && SagRodDesign.Diameter(m) is null;
    }

    /// <summary>Quanto multiplica a força <paramref name="force"/> (kN) da barra na ligação: 45/F abaixo da mínima, senão 1.</summary>
    internal static double Scale(StructuralModel model, Member m, double force) =>
        force > Noise && force < Value && Applies(model, m) ? Value / force : 1;

    /// <summary><see cref="BracingDesign.GoverningAxial"/> com a força mínima: tração e compressão crescem juntas até a maior chegar a 45 kN.</summary>
    internal static (string Combination, double Tension, double Compression) Axial(StructuralModel model, IDesignForces forces, Member m, int node)
    {
        var (name, tension, compression) = BracingDesign.GoverningAxial(forces, m, node);
        var k = Scale(model, m, Math.Max(tension, compression));
        return (name, tension * k, compression * k);
    }

    /// <summary>Aviso na trilha, sem veredito: a força da análise é menor que a mínima e a conta usou a mínima.</summary>
    internal static CalcStep Step(int member, double force) => new()
    {
        Id = $"{StepId}.{member}.aviso",
        Title = "Força mínima da ligação",
        Formula = "F_Sd ≥ 45 kN",
        Symbols = [new("F_Sd", force, "kN", $"maior força da barra {member} na ligação, da análise")],
        Value = Value,
        Unit = "kN",
        Norm = Nbr8800.Ref("6.1.5.2"),
        Comment = Warning(force),
    };

    /// <summary>Começo do id do aviso na trilha; o fim ".aviso" leva o texto ao memorial e à situação "atende com aviso" da lista.</summary>
    public const string StepId = "ligacao.forca-minima";

    private static string Warning(double force) => string.Create(CultureInfo.GetCultureInfo("pt-BR"),
        $"A força de cálculo ({force:0.0} kN) é menor que 45 kN; a NBR 8800:2024, 6.1.5.2, pede que a ligação seja dimensionada para 45 kN, e a conta usou 45 kN.");
}
