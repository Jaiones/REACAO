using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Força mínima da ligação (NBR 8800:2024, 6.1.5.2): abaixo de 45 kN a força de cálculo sobe a 45 kN,
/// na direção e no sentido da atuante. O momento fica o da análise. Fora, pela norma: terça, travessa de fechamento e tirante
/// de barra redonda. Fora por escolha do programa: o nó de treliça soldado barra com barra (U e tubo) e a mão-francesa, que a norma
/// não dispensa. Os dois saem com o aviso na trilha.
/// </summary>
public static class MinimumForce
{
    /// <summary>Força mínima (kN).</summary>
    public const double Value = 45;

    // Abaixo disto a força é ruído do cálculo, sem direção definida.
    private const double Noise = 0.01;

    /// <summary>A regra vale para a ligação desta barra.</summary>
    public static bool Applies(StructuralModel model, Member m)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(m);
        return m.Design?.Role != MemberRole.Purlin && SagRodDesign.Diameter(m) is null && !FlyBraced(model, m);
    }

    /// <summary>A mão-francesa abaixo da mínima, que sai só com o aviso.</summary>
    internal static bool OnlyWarns(StructuralModel model, Member m, double force) => force > Noise && force < Value && FlyBraced(model, m);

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

    /// <summary>Passo que registra na trilha se a mínima foi usada, sem veredito.</summary>
    internal static CalcStep Step(Member m, double force, bool applied) => new()
    {
        Id = $"ligacao.forca-minima.{m.Id}",
        Title = "Força mínima da ligação",
        Formula = "F_Sd ≥ 45 kN",
        Symbols = [new("F_Sd", force, "kN", $"maior força da barra {m.Id} na ligação, da análise")],
        Value = Value,
        Unit = "kN",
        Norm = Nbr8800.Ref("6.1.5.2"),
        Comment = applied
            ? "A ligação foi verificada para 45 kN, na direção e no sentido da força da análise."
            : "Nó soldado barra com barra ou mão-francesa: verificado com a força da análise, sem a mínima de 45 kN da norma.",
    };

    // Contraventamento com uma ponta num nó em que só chegam terças (e outros contraventamentos).
    private static bool FlyBraced(StructuralModel model, Member m) => m.Design?.Role == MemberRole.Brace && new[] { m.Start.Id, m.End.Id }.Any(node =>
    {
        var others = model.Members.Where(x => x.Id != m.Id && (x.Start.Id == node || x.End.Id == node)).Select(x => x.Design?.Role).ToList();
        return others.Contains(MemberRole.Purlin) && others.All(x => x is MemberRole.Purlin or MemberRole.Brace);
    });
}
