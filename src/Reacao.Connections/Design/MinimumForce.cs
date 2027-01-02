using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Força mínima da ligação, cada norma no seu perfil (decisão do João, 29/12/2026). Laminado e soldado (NBR 8800:2024,
/// 6.1.5.2): abaixo de 45 kN a força de cálculo sobe a 45 kN, na direção e no sentido da atuante; fora, pela norma: terça,
/// travessa de fechamento e tirante de barra redonda. Formado a frio (NBR 14762:2010, 10.1-a): 50 % da força axial resistente
/// de cálculo da barra, na tração ou na compressão, a que comanda o dimensionamento dela. O momento fica o da análise.
/// </summary>
public static class MinimumForce
{
    /// <summary>Força mínima no perfil laminado ou soldado (kN).</summary>
    public const double Value = 45;

    // Abaixo disto a força é ruído do cálculo, sem direção definida.
    internal const double Noise = 0.01;

    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    /// <param name="ColdFormed">Pela NBR 14762; senão, pela NBR 8800.</param>
    /// <param name="Tension">No formado a frio, a tração comanda a barra; senão, a compressão.</param>
    internal sealed record Rule(double Value, bool ColdFormed = false, bool Tension = false);

    // Por fonte de esforços e barra: a resistência à compressão passa pelo dimensionamento da barra.
    private static readonly ConditionalWeakTable<IDesignForces, ConcurrentDictionary<Member, Rule>> Rules = [];

    /// <summary>A regra vale para a ligação desta barra.</summary>
    public static bool Applies(StructuralModel model, Member m)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(m);
        return m.Design?.Role != MemberRole.Purlin && SagRodDesign.Diameter(m) is null;
    }

    /// <summary>A força mínima da ligação da barra (kN) e a norma de que ela vem.</summary>
    internal static Rule Of(StructuralModel model, IDesignForces forces, Member m) =>
        Rules.GetValue(forces, _ => []).GetOrAdd(m, _ => BracingDesign.Section(m) is { ColdFormed: true } s ? Half(model, forces, m, s.Area) : new Rule(Value));

    private static Rule Half(StructuralModel model, IDesignForces forces, Member m, double area)
    {
        var fy = ConnectionMaterials.Steel(m.Material).Fy;
        var stations = forces.Combinations.Where(c => c.Ultimate).SelectMany(c => forces.Stations(m.Id, c.Name)).ToList();
        var (tension, compression) = (stations.Select(f => f.N).DefaultIfEmpty(0).Max(), stations.Select(f => -f.N).DefaultIfEmpty(0).Max());
        var nt = area * fy / 1.10; // 9.6.2-a
        // Sem conta de compressão (flambagem dispensada na barra), a seção bruta, a favor da segurança.
        var nc = new SteelMemberDesigner().Check(model, new Compression(), [m.Id]).SelectMany(r => r.Checks)
            .Where(c => c.Id is "nbr14762.compressao" or "nbr14762.distorcional").Select(c => c.Trail.Value).DefaultIfEmpty(area * fy / 1.20).Min();
        return tension / nt >= compression / nc ? new Rule(0.5 * nt, true, true) : new Rule(0.5 * nc, true);
    }

    /// <summary>Compressão unitária, para ler do dimensionamento da barra a N_c,Rd dela.</summary>
    private sealed class Compression : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("N", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => [new(0, -1, 0, 0, 0, 0, 0)];
    }

    /// <summary>Quanto multiplica a força <paramref name="force"/> (kN) da barra na ligação: mínima/F abaixo da mínima, senão 1.</summary>
    internal static double Scale(StructuralModel model, IDesignForces forces, Member m, double force) =>
        force > Noise && Applies(model, m) ? Math.Max(1, Of(model, forces, m).Value / force) : 1;

    /// <summary>
    /// <see cref="Scale"/> da viga articulada pela alma. A metade da resistência axial (NBR 14762, 10.1-a) é da barra tracionada ou
    /// comprimida: a viga formada a frio fica com os esforços da análise.
    /// </summary>
    internal static double BeamScale(StructuralModel model, IDesignForces forces, Member beam, double force) =>
        WebShape.Of(beam) is { ColdFormed: true } ? 1 : Scale(model, forces, beam, force);

    /// <summary><see cref="BracingDesign.GoverningAxial"/> com a força mínima: tração e compressão crescem juntas até a maior chegar a ela.</summary>
    internal static (string Combination, double Tension, double Compression) Axial(StructuralModel model, IDesignForces forces, Member m, int node)
    {
        var (name, tension, compression) = BracingDesign.GoverningAxial(forces, m, node);
        var k = EndScale(model, forces, m, node);
        return (name, tension * k, compression * k);
    }

    /// <summary>A maior força da ponta que a ligação na cartela leva (kN): a normal ou, na viga de tubo, a resultante com a cortante.</summary>
    internal static double EndForce(StructuralModel model, IDesignForces forces, Member m, int node)
    {
        var (_, tension, compression) = BracingDesign.GoverningAxial(forces, m, node);
        return BracingTemplates.TubeBeam(m, node, model)
            ? forces.Combinations.Where(k => k.Ultimate).Select(k => forces.Stations(m.Id, k.Name)).Where(s => s.Count > 0)
                .Select(s => m.Start.Id == node ? s[0] : s[^1]).Select(f => Math.Sqrt(f.N * f.N + f.Vy * f.Vy + f.Vz * f.Vz)).DefaultIfEmpty(0).Max()
            : Math.Max(tension, compression);
    }

    internal static double EndScale(StructuralModel model, IDesignForces forces, Member m, int node) => Scale(model, forces, m, EndForce(model, forces, m, node));

    /// <summary>Cortante e momentos da ponta na cartela. Na viga de tubo, as cortantes crescem com a força mínima; o momento fica o da análise.</summary>
    internal static (double Shear, double Moment, double OutShear, double OutMoment, double Torsion) Ends(StructuralModel model, IDesignForces forces, Member m, int node, Vector3 normal)
    {
        var f = BracingDesign.EndForces(forces, m, node, normal);
        var k = BracingTemplates.TubeBeam(m, node, model) ? EndScale(model, forces, m, node) : 1;
        return f with { Shear = f.Shear * k, OutShear = f.OutShear * k };
    }

    /// <summary>
    /// As cargas da malha com a força mínima: N e as cortantes da barra crescem juntas até a maior força dela (com o binário
    /// M/d das mesas, <see cref="SpliceDesign.LargestForce"/>) chegar à mínima; o momento fica o da análise. A base de pilar não entra.
    /// </summary>
    internal static IReadOnlyList<MemberLoad> Raise(StructuralModel model, IDesignForces forces, SteelConnection c, IReadOnlyList<MemberLoad> loads) =>
        c.SupportingMember == 0 ? loads
        : [.. loads.Select(l => model.Members.FirstOrDefault(m => m.Id == l.Member) is { } m && Scale(model, forces, m, SpliceDesign.LargestForce(model, forces, c, m)) is > 1 and var k
            ? l with { Force = l.Force * k } : l)];

    /// <summary>Aviso na trilha, sem veredito: a força da análise é menor que a mínima e a conta usou a mínima.</summary>
    internal static CalcStep Step(int member, double force, Rule? rule = null)
    {
        rule ??= new Rule(Value);
        var symbol = new TrailSymbol("F_Sd", force, "kN", $"maior força da barra {member} na ligação, da análise");
        var kind = rule.Tension ? "tração" : "compressão";
        return new()
        {
            Id = $"{StepId}.{member}.aviso",
            Title = "Força mínima da ligação",
            Formula = rule.ColdFormed ? "F_Sd ≥ 0,5·N_Rd" : "F_Sd ≥ 45 kN",
            Symbols = rule.ColdFormed ? [symbol, new("N_Rd", 2 * rule.Value, "kN", $"força axial resistente de cálculo da barra, na {kind} (a que comanda a barra)")] : [symbol],
            Value = rule.Value,
            Unit = "kN",
            Norm = rule.ColdFormed ? Nbr14762.Ref("10.1-a") : Nbr8800.Ref("6.1.5.2"),
            Comment = rule.ColdFormed
                ? string.Create(Portuguese, $"A força de cálculo ({force:0.0} kN) é menor que metade da resistência da barra à {kind} ({rule.Value:0.0} kN); a NBR 14762:2010, 10.1-a, pede que a ligação do perfil formado a frio seja dimensionada para ao menos essa metade, e a conta usou {rule.Value:0.0} kN.")
                : string.Create(Portuguese, $"A força de cálculo ({force:0.0} kN) é menor que 45 kN; a NBR 8800:2024, 6.1.5.2, pede que a ligação seja dimensionada para 45 kN, e a conta usou 45 kN."),
        };
    }

    /// <summary>Começo do id do aviso na trilha; o fim ".aviso" leva o texto ao memorial e à situação "atende com aviso" da lista.</summary>
    public const string StepId = "ligacao.forca-minima";
}
