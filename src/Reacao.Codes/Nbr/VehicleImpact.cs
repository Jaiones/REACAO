using System.Globalization;
using Reacao.Core.Model;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Choque acidental de veículo em pilar (NBR 6120:2019, 6.6.1): Tabela 13 nas garagens, em dobro junto à descida de rampa, e
/// Tabela 14 nos pilares ao lado de via, decrescendo até zero a 10 m.
/// </summary>
/// <param name="Along">Força paralela ao fluxo dos veículos, kN.</param>
/// <param name="Across">Força perpendicular ao fluxo, kN; não age junto com a outra.</param>
/// <param name="Height">Altura das forças sobre o piso, m.</param>
/// <param name="Source">Tabela e situação, para a descrição do caso.</param>
public sealed record VehicleImpact(double Along, double Across, double Height, string Source)
{
    /// <summary>Situações possíveis: categorias da Tabela 13 (I a V) e casos da Tabela 14.</summary>
    public static IReadOnlyList<string> Kinds { get; } = ["I", "II", "III", "IV", "V", "sem-protecao", "guia-ate-15", "guia-15-a-50"];

    /// <summary>Verdadeiro nos casos da Tabela 14 (pilar ao lado de via), que pedem a distância à via.</summary>
    public static bool IsStreet(string kind) => kind.Contains('-');

    /// <summary>Forças da situação. A rampa só vale nas garagens e a distância à via (m) só na Tabela 14.</summary>
    public static VehicleImpact Of(string kind, bool nearRamp = false, double distance = 0)
    {
        var rules = Nbr6120.Edition2019.Rules;
        if (IsStreet(kind))
        {
            var street = rules.ColumnImpact(kind, distance);
            return new(street.Fx, street.Fy, street.Height, string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"Tabela 14, {street.Case.ToLowerInvariant()}, a {distance:0.##} m da via"));
        }

        var garage = rules.GarageCategories.FirstOrDefault(c => c.Id == kind)
            ?? throw new ArgumentException($"Categoria \"{kind}\" desconhecida: use {string.Join(", ", Kinds)}.", nameof(kind));
        var factor = nearRamp ? rules.RampColumnFactor : 1;
        return new(garage.Fx * factor, garage.Fy * factor, garage.ForceHeight, $"Tabela 13, categoria {kind}" + (nearRamp ? ", junto à descida de rampa" : ""));
    }

    /// <summary>
    /// Casos excepcionais, quatro por pilar: a força ao longo e a de través, nos dois sentidos. Cada combinação excepcional leva um
    /// caso só (NBR 8681), então os choques não se somam. O piso é a cota dada ou, sem ela, o pé de cada pilar.
    /// </summary>
    // shortcut: fluxo só ao longo de X ou Y globais; girar a força quando a garagem for em ângulo com os eixos.
    public IReadOnlyList<LoadCase> Cases(IEnumerable<Member> columns, bool flowAlongY = false, double? floor = null)
    {
        if (Along <= 0)
            throw new ArgumentException("A 10 m ou mais da via não há força de choque a considerar (Tabela 14).");
        var cases = new List<LoadCase>();
        foreach (var m in columns)
        {
            var (a, b) = (m.StartPoint, m.EndPoint);
            if (Math.Abs(b.Z - a.Z) < 0.9 * m.Length)
                throw new ArgumentException($"A barra {m.Id} não é um pilar.");
            var z = (floor ?? Math.Min(a.Z, b.Z)) + Height;
            var position = (z - a.Z) / (b.Z - a.Z) * m.Length;
            if (position < -1e-9 || position > m.Length + 1e-9)
                throw new ArgumentException(string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"A altura do choque (cota {z:0.##} m) fica fora da barra {m.Id}."));
            foreach (var (axis, force) in new[] { ("X", flowAlongY ? Across : Along), ("Y", flowAlongY ? Along : Across) })
                foreach (var sign in new[] { 1, -1 })
                {
                    var c = new LoadCase($"Choque P{m.Id} {(sign > 0 ? "+" : "−")}{axis}") { Nature = LoadNature.Exceptional, Description = $"Choque de veículo (NBR 6120:2019, 6.6.1, {Source})" };
                    c.Add(new MemberPointLoad(m, axis == "X" ? LoadDirection.GlobalX : LoadDirection.GlobalY, sign * force, position));
                    cases.Add(c);
                }
        }

        return cases;
    }
}
