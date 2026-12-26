using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Wind;

/// <summary>
/// Vento na montagem (ABNT NBR 6123:2023): estrutura ainda sem fechamento, só as barras. Cada barra leva o vento de barra
/// isolada da Tabela 26 (<see cref="MemberWindLoads.IsolatedBars"/>), sem proteção de uma barra pela outra (a favor da
/// segurança), com o S3 do Grupo 5 da Tabela 4 (estrutura durante a construção). Os casos verificam o contraventamento
/// provisório: a direção sem diagonal no plano do vento sai com aviso.
/// </summary>
public static class ErectionWind
{
    /// <summary>Grupo do S3 da Tabela 4 para estrutura durante a construção (até 2 anos).</summary>
    public const int S3Group = 5;

    public static IReadOnlyList<MemberWindCase> Cases(
        IReadOnlyList<Member> members, Nbr6123 code, double v0, double s1, TerrainCategory category, BuildingClass buildingClass,
        IEnumerable<double> directions)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(directions);
        var ground = members.Count == 0 ? 0 : members.Min(m => Math.Min(m.Start.Z, m.End.Z));
        var q = MemberWindLoads.Pressure(code, v0, s1, category, buildingClass, S3Group, ground);
        var braces = members.Where(m => m.Design?.Role is MemberRole.Brace or MemberRole.Tie).Select(Axis)
            .Where(a => Math.Abs(a.Z) is > 0.05 and < 0.95).ToList();
        return directions.Select(d =>
        {
            var c = MemberWindLoads.IsolatedBars($"Vento montagem {d:0.##}°", members, code, q, d);
            var wind = new Vector3(Math.Cos(d * Math.PI / 180), Math.Sin(d * Math.PI / 180), 0);
            // Diagonal num plano vertical que contém o vento: componente horizontal dela ao longo do vento.
            var braced = braces.Any(a => Math.Abs(a.X * wind.X + a.Y * wind.Y) > 0.3 * Math.Sqrt(a.X * a.X + a.Y * a.Y));
            IReadOnlyList<string> notes = braced ? [] :
                [$"Vento na montagem a {d:0.##}°: nenhuma diagonal de contraventamento (barra com papel de diagonal ou tirante) no plano do vento. Confira se os pilares engastados seguram a estrutura sem fechamento ou lance o contraventamento provisório."];
            // Só nas combinações de construção (NBR 8681): o vento da estrutura nua não soma com o prédio pronto.
            c.Case.Occurrence = LoadOccurrence.SpecialOrConstruction;
            return c with { Warnings = [.. c.Warnings, .. notes] };
        }).ToList();
    }

    private static Vector3 Axis(Member m)
    {
        var (dx, dy, dz) = (m.End.X - m.Start.X, m.End.Y - m.Start.Y, m.End.Z - m.Start.Z);
        var l = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        return new Vector3(dx / l, dy / l, dz / l);
    }
}
