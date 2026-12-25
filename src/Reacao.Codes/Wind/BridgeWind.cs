using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Wind;

/// <summary>Tipo estrutural da ponte para a taxa de amortecimento (11.5.1, Tabela 36 e pontes suspensas).</summary>
public enum BridgeStructure
{
    SteelWeldedAsphalt,
    SteelWeldedConcreteDeck,
    SteelBolted,
    SteelRiveted,
    ReinforcedConcrete,
    PrestressedFull,
    PrestressedPartial,
    CompositePlateGirder,
    CompositeTruss,
    Aluminium,
    Timber,
    FibreComposite,
    CableStayedConcrete,
    CableStayedSteel,
    SuspensionConcrete,
    SuspensionSteel,
}

/// <summary>Fenômeno aeroelástico do tabuleiro ou do mastro com a sua velocidade crítica mínima (11.5.3 a 11.5.6).</summary>
public enum BridgeInstability
{
    VortexShedding,
    Flutter,
    TorsionalDivergence,
    Galloping,
}

/// <summary>
/// Forças estáticas por metro de tabuleiro (11.3), kN/m e kN·m/m: <paramref name="Fx"/> transversal, <paramref name="FzUp"/>
/// e <paramref name="FzDown"/> as duas sustentações (sinal + para cima) da expressão de 11.3.3, <paramref name="Torsion"/>
/// o momento da maior |Fz| com a excentricidade B/4 a barlavento, e <paramref name="Fy"/> o atrito ao longo do eixo.
/// </summary>
public sealed record BridgeDeckLoads(double Cx, double CzUp, double CzDown, double Fx, double FzUp, double FzDown, double Torsion, double Fy);

/// <summary>
/// Vento em pontes, Seção 11 da ABNT NBR 6123:2023 (ADR 0120): parâmetro de susceptibilidade P_ae e classe (11.2.2,
/// Tabela 35), coeficientes e forças estáticas no tabuleiro (11.3, só Classe 1), amortecimento (Tabela 36) e velocidades
/// críticas mínimas (11.5). Unidades: m, s, kg, kN. As velocidades críticas e a frequência vêm de ensaio ou da análise
/// modal; quem chama as passa. Seções fora da Figura 27, α ≠ 0° e a análise aeroelástica ficam fora (pedem túnel).
/// </summary>
public sealed class BridgeWind
{
    private readonly BridgeWindData _d;
    private readonly VortexShedding _vortex;

    public BridgeWind(Nbr6123 code)
    {
        ArgumentNullException.ThrowIfNull(code);
        _d = code.Raw.Pontes ?? throw new NotSupportedException($"Vento em pontes não cadastrado na {code.Designation}:{code.Edition}.");
        _vortex = new VortexShedding(code);
    }

    /// <summary>Velocidade média horária no tabuleiro, V̄ae = 0,65·V0·S1·S3·bm·(z/10)^p (11.2.2, Tabela 35), m/s.</summary>
    public double MeanHourlySpeed(double v0, double s1, double s3, TerrainCategory category, double z)
    {
        var i = (int)category - 1;
        return _d.Suscetibilidade.FatorVelocidade * v0 * s1 * s3 * _d.MediaHoraria.Bm[i] * Math.Pow(z / 10, _d.MediaHoraria.P[i]);
    }

    /// <summary>
    /// P_ae = (ρ·B²/m)·(16·V̄ae²/(B·Lp·fv²)) (11.2.2): <paramref name="width"/> B, <paramref name="massPerLength"/> m em kg/m,
    /// <paramref name="span"/> o maior vão Lp, <paramref name="frequency"/> fv do 1º modo de flexão vertical, Hz.
    /// </summary>
    public double Susceptibility(double width, double massPerLength, double span, double frequency, double meanHourlySpeed)
    {
        if (!(width > 0 && massPerLength > 0 && span > 0 && frequency > 0)) throw new ArgumentOutOfRangeException(nameof(width), "B, m, Lp e fv devem ser positivos.");
        return _d.MassaEspecificaAr * width * width / massPerLength
            * (_d.Suscetibilidade.Fator16 * meanHourlySpeed * meanHourlySpeed / (width * span * frequency * frequency));
    }

    /// <summary>Classe 1 (P_ae &lt; 0,04, estática basta), 2 (até 1,0, avaliar a dinâmica) ou 3 (análise aeroelástica), 11.2.2.</summary>
    public int SusceptibilityClass(double pae) =>
        pae < _d.Suscetibilidade.LimiteClasse1 ? 1 : pae <= _d.Suscetibilidade.LimiteClasse2 ? 2 : 3;

    /// <summary>Cx = 0,21 + 1,9304·(B/Heq)^−1,279 (11.3.2), α = 0°.</summary>
    public double Cx(double widthOverHeight) => _d.ForcaX.A + _d.ForcaX.B * Math.Pow(Positive(widthOverHeight), _d.ForcaX.Expoente);

    /// <summary>Cz = −0,0428·(B/Heq) ± 0,7472 (11.3.3), α = 0°, sem superelevação; as duas raízes, + para cima.</summary>
    public (double Up, double Down) Cz(double widthOverHeight)
    {
        var m = _d.ForcaZ.Inclinacao * Positive(widthOverHeight);
        return (m + _d.ForcaZ.Parcela, m - _d.ForcaZ.Parcela);
    }

    /// <summary>
    /// Forças por metro de tabuleiro (11.3.1): Fx = ½ρVk²·B·Cx e Fz = ½ρVk²·B·Cz, com Vk no nível do tabuleiro calculada
    /// com o S3 do Grupo 1 (quem chama passa). <paramref name="simplifiedLift"/> troca Cz pelo ±1,0 de 11.3.3;
    /// <paramref name="trussGirders"/> dá Fy = 50 % de Fx (longarinas treliçadas) em vez de 25 % (11.3.4).
    /// </summary>
    public BridgeDeckLoads DeckLoads(double vk, double width, double equivalentHeight, bool trussGirders = false, bool simplifiedLift = false)
    {
        var r = Positive(width) / Positive(equivalentHeight);
        var cx = Cx(r);
        var (up, down) = simplifiedLift ? (_d.ForcaZ.Simplificado, -_d.ForcaZ.Simplificado) : Cz(r);
        var qb = 0.5 * _d.MassaEspecificaAr * vk * vk / 1000 * width;
        var fx = qb * cx;
        var torsion = Math.Max(Math.Abs(up), Math.Abs(down)) * qb * _d.ForcaZ.ExcentricidadeSobreB * width;
        return new BridgeDeckLoads(cx, up, down, fx, qb * up, qb * down, torsion, (trussGirders ? _d.ForcaY.Trelicadas : _d.ForcaY.FacesSolidas) * fx);
    }

    /// <summary>Taxa de amortecimento ζ (fração) do modo fundamental, 11.5.1 e Tabela 36.</summary>
    public double Damping(BridgeStructure structure)
    {
        var a = _d.Amortecimento;
        return structure switch
        {
            BridgeStructure.SteelWeldedAsphalt => a.AcoAsfalto,
            BridgeStructure.SteelWeldedConcreteDeck => a.AcoConcreto,
            BridgeStructure.SteelBolted => a.AcoParafusada,
            BridgeStructure.SteelRiveted => a.AcoRebitada,
            BridgeStructure.ReinforcedConcrete => a.ConcretoArmado,
            BridgeStructure.PrestressedFull => a.ConcretoProtensaoCompleta,
            BridgeStructure.PrestressedPartial => a.ConcretoProtensaoParcial,
            BridgeStructure.CompositePlateGirder => a.MistaAlmaCheia,
            BridgeStructure.CompositeTruss => a.MistaTrelicada,
            BridgeStructure.Aluminium => a.Aluminio,
            BridgeStructure.Timber => a.Madeira,
            BridgeStructure.FibreComposite => a.Composito,
            BridgeStructure.CableStayedConcrete => a.EstaiadaConcreto,
            BridgeStructure.CableStayedSteel => a.EstaiadaAco,
            BridgeStructure.SuspensionConcrete => a.SuspensaConcreto,
            _ => a.SuspensaAco,
        };
    }

    /// <summary>
    /// Velocidade crítica mínima do fenômeno (11.5.3 a 11.5.6): 1,25 (vórtices, galope) ou 2,0 (drapejamento, divergência
    /// torcional) vezes V0·S1·S2(600 s)·S3 na cota z, m/s.
    /// </summary>
    public double RequiredCriticalSpeed(BridgeInstability phenomenon, double v0, double s1, double s3, TerrainCategory category, double z)
    {
        var c = _d.VelocidadeCritica;
        var factor = phenomenon switch
        {
            BridgeInstability.VortexShedding => c.Vortices,
            BridgeInstability.Galloping => c.Galope,
            BridgeInstability.Flutter => c.Drapejamento,
            _ => c.Divergencia,
        };
        return factor * _vortex.MeanSpeed(v0, s1, s3, category, z);
    }

    /// <summary>Vórtices no tabuleiro (11.5.3): dispensado com fv ≥ 5 Hz ou com a velocidade crítica acima da mínima.</summary>
    public bool VortexCheckPasses(double frequency, double criticalSpeed, double v0, double s1, double s3, TerrainCategory category, double z) =>
        frequency >= _d.VelocidadeCritica.FrequenciaDispensaVortices
        || criticalSpeed > RequiredCriticalSpeed(BridgeInstability.VortexShedding, v0, s1, s3, category, z);

    /// <summary>
    /// Casos de vento no tabuleiro a partir das forças por metro (11.3): quatro casos, vento para um lado e para o outro da
    /// ponte, cada um com a sustentação para cima e para baixo. Barras que recebem: as selecionadas que seguem o eixo do
    /// tabuleiro (direção média horizontal das barras; as transversais ficam de fora, com aviso). Com várias longarinas
    /// paralelas, Fx, Fz e Fy se dividem igualmente entre elas e a torção vira um binário de forças verticais
    /// proporcionais à distância de cada longarina ao centro; com uma só, a torção entra como momento distribuído no eixo
    /// dela. A torção tem o valor de 11.3.3 (maior |Fz| com braço B/4) e o sentido da sustentação do caso aplicada a
    /// barlavento. Fy vai no sentido do eixo, junto com Fx.
    /// </summary>
    public static IReadOnlyList<MemberWindCase> DeckCases(string prefix, IEnumerable<Member> members, BridgeDeckLoads loads)
    {
        ArgumentNullException.ThrowIfNull(loads);
        var list = members?.ToList() ?? throw new ArgumentNullException(nameof(members));
        var dirs = list.Select(m => m.EndPoint - m.StartPoint).Select(d => new Vector3(d.X, d.Y, 0)).Where(d => d.Length > 1e-6).ToList();
        if (dirs.Count == 0) throw new ArgumentException("Selecione as barras do tabuleiro (longarinas ao longo do eixo).", nameof(members));
        // eixo pela barra mais longa em planta, somada às quase paralelas a ela (transversinas ficam de fora)
        var first = dirs.OrderByDescending(d => d.Length).First();
        var sum = dirs.Where(d => Math.Abs(Vector3.Dot(d, first)) > 0.9 * d.Length * first.Length)
            .Aggregate(new Vector3(0, 0, 0), (a, d) => a + (Vector3.Dot(d, first) >= 0 ? d : d * -1));
        var axis = sum * (1 / sum.Length);
        var across = new Vector3(-axis.Y, axis.X, 0); // ẑ × eixo
        var along = list.Where(m =>
        {
            var d = m.EndPoint - m.StartPoint;
            return d.Length > 1e-6 && Math.Abs(Vector3.Dot(d * (1 / d.Length), axis)) > 0.9;
        }).ToList();
        var warnings = new List<string>();
        if (along.Count < list.Count)
            warnings.Add($"{list.Count - along.Count} barra(s) fora do eixo do tabuleiro sem vento de ponte.");
        if (along.Count == 0) throw new ArgumentException("Nenhuma barra selecionada segue o eixo do tabuleiro.", nameof(members));
        double T(Member m) => Vector3.Dot((m.StartPoint + m.EndPoint) * 0.5, across);
        // Tabuleiro rígido na seção (Courbon): cada longarina leva a parcela da sua rigidez. Fz e torção pela inércia
        // vertical (Iy), Fx pela lateral (Iz), Fy pela área; sem a propriedade em alguma longarina, por igual.
        var lines = along.GroupBy(m => Math.Round(T(m) / 0.05))
            .Select(g => (T: g.Average(T), Members: g.ToList(), V: g.Average(m => m.Section.InertiaY), H: g.Average(m => m.Section.InertiaZ), A: g.Average(m => m.Section.Area)))
            .ToList();
        var n = lines.Count;
        double[] Share(Func<(double T, List<Member> Members, double V, double H, double A), double> k, string what)
        {
            if (lines.All(l => k(l) > 0)) return lines.Select(l => k(l)).ToArray();
            if (n > 1) warnings.Add($"Longarina sem {what}: a parcela correspondente foi dividida por igual.");
            return lines.Select(_ => 1.0).ToArray();
        }
        var kv = Share(l => l.V, "inércia vertical (Iy)");
        var kh = Share(l => l.H, "inércia lateral (Iz)");
        var ka = Share(l => l.A, "área");
        var (sv, sh, sa) = (kv.Sum(), kh.Sum(), ka.Sum());
        var deck = lines.Average(l => l.T); // a carga age no meio das longarinas
        var stiff = lines.Select((l, i) => kv[i] * l.T).Sum() / sv;
        var sumKe2 = lines.Select((l, i) => kv[i] * (l.T - stiff) * (l.T - stiff)).Sum();
        var cases = new List<MemberWindCase>();
        foreach (var side in new[] { 1, -1 })
            foreach (var (lift, label) in new[] { (loads.FzUp, "sustentação para cima"), (loads.FzDown, "sustentação para baixo") })
            {
                var name = $"{prefix} {(side > 0 ? "+" : "−")}transversal, {label}";
                var lc = new LoadCase(name) { Nature = LoadNature.Wind };
                var torque = -side * Math.Sign(lift) * loads.Torsion; // em torno do eixo; sustentação a barlavento (r = −lado·B/4)
                var aboutStiff = torque + lift * (deck - stiff); // levado ao centro de rigidez
                for (var i = 0; i < n; i++)
                {
                    var horizontal = across * (side * loads.Fx * kh[i] / sh) + axis * (loads.Fy * ka[i] / sa);
                    var fz = lift * kv[i] / sv + (n > 1 && sumKe2 > 1e-12 ? aboutStiff * kv[i] * (lines[i].T - stiff) / sumKe2 : 0);
                    foreach (var m in lines[i].Members)
                    {
                        if (Math.Abs(horizontal.X) > 1e-9) lc.Add(new MemberUniformLoad(m, LoadDirection.GlobalX, horizontal.X));
                        if (Math.Abs(horizontal.Y) > 1e-9) lc.Add(new MemberUniformLoad(m, LoadDirection.GlobalY, horizontal.Y));
                        if (Math.Abs(fz) > 1e-9) lc.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, fz));
                        if (n == 1 && Math.Abs(torque) > 1e-9)
                        {
                            var r = m.LocalAxes();
                            var sign = Math.Sign(r[0, 0] * axis.X + r[0, 1] * axis.Y);
                            lc.Add(new MemberDistributedMoment(m, LoadDirection.LocalX, sign * torque, sign * torque));
                        }
                    }
                }

                cases.Add(new MemberWindCase(lc, 0, warnings));
            }

        if (n > 1 && sumKe2 <= 1e-12) warnings.Add("Longarinas sem afastamento transversal: torção não aplicada.");
        return cases;
    }

    private static double Positive(double v) => v > 0 ? v : throw new ArgumentOutOfRangeException(nameof(v), "Dimensão deve ser positiva.");
}

internal sealed class BridgeWindData
{
    public string Item { get; set; } = "";
    public double MassaEspecificaAr { get; set; }
    public SusceptibilityData Suscetibilidade { get; set; } = new();
    public HourlyData MediaHoraria { get; set; } = new();
    public XData ForcaX { get; set; } = new();
    public ZData ForcaZ { get; set; } = new();
    public YData ForcaY { get; set; } = new();
    public CriticalData VelocidadeCritica { get; set; } = new();
    public DampingData Amortecimento { get; set; } = new();

    internal sealed class SusceptibilityData
    {
        public string Item { get; set; } = "";
        public double FatorVelocidade { get; set; }
        public double Fator16 { get; set; }
        public double LimiteClasse1 { get; set; }
        public double LimiteClasse2 { get; set; }
    }

    internal sealed class HourlyData
    {
        public string Tabela { get; set; } = "";
        public double[] P { get; set; } = [];
        public double[] Bm { get; set; } = [];
    }

    internal sealed class XData
    {
        public string Item { get; set; } = "";
        public double A { get; set; }
        public double B { get; set; }
        public double Expoente { get; set; }
    }

    internal sealed class ZData
    {
        public string Item { get; set; } = "";
        public double Inclinacao { get; set; }
        public double Parcela { get; set; }
        public double Simplificado { get; set; }
        public double ExcentricidadeSobreB { get; set; }
    }

    internal sealed class YData
    {
        public string Item { get; set; } = "";
        public double FacesSolidas { get; set; }
        public double Trelicadas { get; set; }
    }

    internal sealed class CriticalData
    {
        public string Item { get; set; } = "";
        public double Vortices { get; set; }
        public double FrequenciaDispensaVortices { get; set; }
        public double Drapejamento { get; set; }
        public double Divergencia { get; set; }
        public double Galope { get; set; }
    }

    internal sealed class DampingData
    {
        public string Tabela { get; set; } = "";
        public double AcoAsfalto { get; set; }
        public double AcoConcreto { get; set; }
        public double AcoParafusada { get; set; }
        public double AcoRebitada { get; set; }
        public double ConcretoArmado { get; set; }
        public double ConcretoProtensaoCompleta { get; set; }
        public double ConcretoProtensaoParcial { get; set; }
        public double MistaAlmaCheia { get; set; }
        public double MistaTrelicada { get; set; }
        public double Aluminio { get; set; }
        public double Madeira { get; set; }
        public double Composito { get; set; }
        public double EstaiadaConcreto { get; set; }
        public double EstaiadaAco { get; set; }
        public double SuspensaConcreto { get; set; }
        public double SuspensaAco { get; set; }
    }
}
