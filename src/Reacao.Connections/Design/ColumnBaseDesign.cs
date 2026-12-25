using Reacao.Codes.Trail;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Base de pilar verificada na combinação que governa.</summary>
/// <param name="Combination">Combinação última de maior aproveitamento.</param>
/// <param name="Axial">N_Sd (compressão positiva).</param>
/// <param name="Moment">M_Sd no eixo de maior inércia do pilar.</param>
/// <param name="Shear">V_Sd (resultante das duas cortantes).</param>
/// <param name="Result">Resultado da NBR 8800, 6.7.</param>
public sealed record ColumnBaseCheck(string Combination, double Axial, double Moment, double Shear, ColumnBaseResult Result);

/// <summary>
/// Base de pilar montada (roteiro 8.2c, ADR 0161) sobre <see cref="Nbr8800ColumnBase"/>: as cotas do perfil I de
/// catálogo do pilar e os dados da ligação formam a base da NBR 8800 (6.7), e os esforços são os de todas as barras
/// do nó, em cada combinação (a diagonal presa no pé entra).
/// </summary>
public static class ColumnBaseDesign
{
    /// <summary>A base da NBR 8800 para a ligação, ou o motivo de não montar.</summary>
    public static (ColumnBase? Base, string? Problem) Build(StructuralModel model, ColumnBaseConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var column = model.Members.FirstOrDefault(m => m.Id == c.Column);
        if (column is null)
        {
            return (null, $"Ligação {c.Id}: pilar {c.Column} fora do modelo.");
        }

        double? D(string n) => ConnectionChecks.Dimension(column, n);
        if (D("d") is not { } d || D("bf") is not { } bf || D("tw") is not { } tw)
        {
            return (null, $"Ligação {c.Id}: o pilar {column.Id} não tem perfil I de catálogo.");
        }

        // Tipo 1: chumbadores fora das mesas, a a_1 da face (ℓ_x = d + 4·a_1), então a = d/2 + a_1.
        var arm = c.AnchorArm ?? (c.Type == 1 ? d / 2 + c.A1 : (double?)null);
        if (arm is null)
        {
            return (null, $"Ligação {c.Id}: na base tipo 2 informe o braço a dos chumbadores.");
        }

        return (new ColumnBase(d, bf, tw, c.Type, c.Anchors, c.AnchorDiameter, c.A1, c.A2, arm.Value, c.PlateThickness,
            ConnectionMaterials.Steel(c.PlateSteel), ConnectionMaterials.Steel(c.AnchorSteel), c.Fck, c.ConcreteAreaRatio), null);
    }

    /// <summary>
    /// Verifica a base em todas as combinações últimas e devolve a de maior aproveitamento (as que não atendem vêm
    /// antes). N (tração positiva) vira N_Sd de compressão positiva; o momento é o do eixo de maior inércia.
    /// </summary>
    public static (ColumnBaseCheck? Check, string? Problem) Governing(StructuralModel model, IDesignForces forces, ColumnBaseConnection c)
    {
        var (checks, problem) = Each(model, forces, c);
        return (checks.OrderBy(x => x.Result.Ok ? 1 : 0).ThenByDescending(x => x.Result.Trail.Verdict?.Utilization ?? 0).FirstOrDefault(), problem);
    }

    /// <summary>A base em cada combinação última, ou o motivo de não verificar (lista vazia).</summary>
    internal static (IReadOnlyList<ColumnBaseCheck> Checks, string? Problem) Each(StructuralModel model, IDesignForces forces, ColumnBaseConnection c)
    {
        var (b, problem) = Build(model, c);
        if (b is null)
        {
            return ([], problem);
        }

        var lying = model.Members.First(m => m.Id == c.Column).Section.AxisOnLocalY == SectionAxis.Y;
        List<ColumnBaseCheck> checks;
        try
        {
            checks = ConnectionForces.At(model, forces, c, ForceFilter.All)
                .Select(e =>
                {
                    var f = e.Forces;
                    var (n, m, v) = (-f.N, Math.Abs(lying ? f.Mz : f.My), Math.Sqrt(f.Vy * f.Vy + f.Vz * f.Vz));
                    return new ColumnBaseCheck(e.Combination, n, m, v, WithLug(c, b, n, m, v, Nbr8800ColumnBase.Check(b, n, m, v)));
                })
                .ToList();
        }
        catch (ArgumentException e)
        {
            // Combinação que a 6.7 não cobre (sem força axial): a base fica não verificada, sem derrubar as outras ligações.
            return ([], $"Ligação {c.Id}: {e.Message}");
        }

        return (checks, checks.Count == 0 ? $"Ligação {c.Id}: sem combinação última com esforços no pilar {c.Column}." : null);
    }

    /// <summary>Espessura da argamassa sob a placa, e_n de 6.7.2.4 (m).</summary>
    // shortcut: 25 mm fixos porque o modelo não grava a argamassa; ler da ligação quando o formato tiver o campo.
    public const double Grout = 0.025;

    /// <summary>O dente leva a cortante (6.7.2.4) e a espessura dele e a da placa de base não ficam abaixo de t_pv,min.</summary>
    internal static bool LugHolds(ColumnBaseConnection c, ShearLug lug, double plateThickness, double shear)
    {
        var (resistance, tmin, _) = Nbr8800ColumnBase.ShearLug(lug.Depth, lug.Width, Grout, c.Fck, ConnectionMaterials.Steel(c.PlateSteel), shear, plateThickness);
        return resistance.Trail.Verdict!.Ok && tmin <= lug.Thickness && tmin <= plateThickness;
    }

    /// <summary>
    /// Com dente de cisalhamento, a cortante que o atrito não leva (6.7.2.3) vai para o dente (6.7.2.4): a base passa se só a
    /// cortante falhava, o dente resiste a V_Sd e a espessura dele não fica abaixo de t_pv,min.
    /// </summary>
    private static ColumnBaseResult WithLug(ColumnBaseConnection c, ColumnBase b, double n, double m, double v, ColumnBaseResult r)
    {
        if (r.Ok || c.ShearLug is not { } lug || v <= r.ShearResistance || Nbr8800ColumnBase.Check(b, n, m, 0) is not { Ok: true } rest)
        {
            return r;
        }

        r = rest; // com o dente, o atrito sai da conta
        var (shear, tmin, _) = Nbr8800ColumnBase.ShearLug(lug.Depth, lug.Width, Grout, c.Fck, ConnectionMaterials.Steel(c.PlateSteel), v, c.PlateThickness);
        var ok = LugHolds(c, lug, c.PlateThickness, v);
        r.Trail.Add(shear.Trail);
        r.Trail.Verdict = new TrailVerdict(ok, Math.Max(r.Trail.Verdict?.Utilization ?? 0, Math.Max(shear.Trail.Verdict!.Utilization, tmin / lug.Thickness)));
        r.Trail.Comment = ok ? "Cortante no dente de cisalhamento (6.7.2.4); demais condições de 6.7.1.5 atendidas."
            : $"Dente de cisalhamento insuficiente (6.7.2.4): V_Rd = {shear.Resistance:F1} kN, t_pv,min = {tmin * 1000:F1} mm.";
        return r with { Ok = ok };
    }
}
