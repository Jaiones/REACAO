using Reacao.Codes;
using Reacao.Codes.Nbr;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Resistência ao momento da chapa de extremidade parafusada (estendida ou rente, com ou sem mísula) na mesa do pilar ou
/// contra outra chapa (cumeeira), pelo método dos componentes da EN 1993-1-8:2005, 6.2.7 (a NBR 8800 não traz o
/// cálculo; os γ e a tração do parafuso entram pela NBR). Cada linha tracionada é um T equivalente (6.2.4, Tabela 6.2,
/// modos 1 a 3 com o efeito alavanca, método 2 com e_w = d_w/4) na mesa do pilar (Tabelas 6.4 e 6.5) e na chapa
/// (Tabela 6.6, α da Figura 6.11), sozinha e em grupo com as de cima; mais a alma do pilar à tração (6.2.6.3) e a
/// alma da viga à tração (6.2.6.8). A compressão é o menor entre a alma do pilar (6.2.6.2, ou o enrijecedor) e a mesa
/// da viga (6.2.6.7); o painel da alma do pilar ao cisalhamento (6.2.6.1) limita a soma com β (5.3). As forças das
/// linhas caem de baixo para cima até o equilíbrio e M_j,Rd = Σ h_r·F_tr,Rd (6.25). Sequência como no SCI P398, seção 2.
/// <para>
/// Medidas em m, forças em kN, tensões em kN/m². Só as linhas acima da meia altura da viga contam à tração (as de baixo
/// ficam para a cortante, como no P398).
/// </para>
/// </summary>
public static class EndPlateMomentDesign
{
    private const string Prefix = "ligacao.momento";

    /// <summary>Pilar com a chapa na mesa. Enrijecedores na altura das mesas da viga, de largura <paramref name="StiffenerWidth"/> (de um lado da alma).</summary>
    /// <param name="Beta">β da Tabela 5.4: 1 na ligação de um lado só, 0 com momentos iguais e opostos dos dois lados.</param>
    public sealed record ColumnSide(double Depth, double Width, double Flange, double Web, double Root, double Fy,
        bool TensionStiffener = false, bool CompressionStiffener = false, double StiffenerWidth = 0, double StiffenerThickness = 0,
        double Snipe = 0.015, double StiffenerWeld = 0.008, double Beta = 1);

    /// <summary>A ligação.</summary>
    /// <param name="Depth">Altura da viga na chapa, com a mísula (m).</param>
    /// <param name="BeamMoment">M_c,Rd da viga (kN·m), para a mesa comprimida (6.2.6.7).</param>
    /// <param name="Extension">Chapa acima da face externa da mesa tracionada (m).</param>
    /// <param name="Below">Chapa além da face externa da mesa comprimida (m).</param>
    /// <param name="BoltTension">F_t,Rd de um parafuso (kN).</param>
    /// <param name="HeadWidth">Largura da cabeça ou da arruela, d_w (m).</param>
    /// <param name="Rows">Da face externa da mesa tracionada a cada linha de parafusos (m), positivo para dentro da viga, negativo na parte estendida.</param>
    /// <param name="BoltDiameter">Diâmetro do parafuso (m), para a rigidez; zero = d_w/1,65.</param>
    /// <param name="CompressionWeld">Perna da solda da mesa comprimida (m); nula = a da mesa tracionada.</param>
    /// <param name="Column">Pilar; nulo na cumeeira (chapa contra chapa igual, só o lado da viga conta).</param>
    /// <param name="BoltShear">F_v,Rd de um parafuso (kN), para a cortante; zero = não verifica.</param>
    /// <param name="BeamArea">Área da viga (m²), para o limite de 5% de N_pl,Rd de 6.2.7.1(2); zero = não verifica a normal.</param>
    /// <param name="WeldStrength">f_w do eletrodo (kN/m²), para as soldas da viga na chapa; zero = não verifica as soldas.</param>
    public sealed record Joint(double Depth, double BeamWidth, double BeamFlange, double BeamWeb, double BeamFy, double BeamMoment,
        double PlateWidth, double PlateThickness, double PlateFy, double Extension, double Below, double FlangeWeld, double WebWeld,
        double Gauge, double BoltTension, double HeadWidth, IReadOnlyList<double> Rows, ColumnSide? Column,
        double GammaM0 = Nbr8800.GammaA1, double GammaM1 = Nbr8800.GammaA1, double? CompressionWeld = null, double BoltDiameter = 0,
        double BoltShear = 0, double BeamArea = 0, double WeldStrength = 0);

    /// <summary>Forças efetivas das linhas tracionadas (de cima para baixo), braços até o centro da mesa comprimida, compressão e M_j,Rd (kN·m).</summary>
    /// <param name="Stiffness">Rigidez inicial S_j,ini (kN·m/rad, E = 200 GPa), 6.3.1 com μ = 1.</param>
    /// <param name="Tension">N_j,Rd à tração (kN): as linhas tracionadas deste lado, antes do corte do equilíbrio.</param>
    /// <param name="Shear">V_j,Rd (kN): as linhas fora da tração com F_v,Rd e as tracionadas com 0,4/1,4 dele (Tabela 3.4).</param>
    public sealed record Result(IReadOnlyList<double> RowForces, IReadOnlyList<double> Levers, double Compression, double Moment, CalcStep Trail,
        double Stiffness = double.NaN, double Tension = double.NaN, double Shear = double.NaN);

    /// <summary>T equivalente: comprimentos efetivos não circular (nc) e circular (cp), m, n, e soma das trações dos parafusos.</summary>
    private readonly record struct TStub(double Nc, double Cp, double M, double N, double Ew, double T, double Fy, double Bolts);

    /// <summary>Menor dos três modos da Tabela 6.2 (kN), o ℓ_eff do modo que governa (para a alma tracionada) e o modo (1, 2 ou 3).</summary>
    private static (double F, double Length, int Mode) Resist(TStub s, double gammaM0)
    {
        var l1 = Math.Min(s.Nc, s.Cp);
        var mpl1 = 0.25 * l1 * s.T * s.T * s.Fy / gammaM0;
        var mpl2 = 0.25 * s.Nc * s.T * s.T * s.Fy / gammaM0;
        var f1 = (8 * s.N - 2 * s.Ew) * mpl1 / (2 * s.M * s.N - s.Ew * (s.M + s.N));
        var f2 = (2 * mpl2 + s.N * s.Bolts) / (s.M + s.N);
        var f3 = s.Bolts;
        return f1 <= f2 && f1 <= f3 ? (f1, l1, 1) : f2 <= f3 ? (f2, s.Nc, 2) : (f3, s.Nc, 3);
    }

    /// <summary>Nomes dos modos de ruptura do T equivalente (Tabela 6.2), pelo número.</summary>
    private static readonly string[] Modes = { "", "modo 1 (escoamento da chapa)", "modo 2 (parafusos com escoamento da chapa)", "modo 3 (ruptura dos parafusos)" };

    /// <summary>α da Figura 6.11 pelas expressões do SCI P398, apêndice G (entre 4,45 e 8).</summary>
    internal static double Alpha(double lambda1, double lambda2)
    {
        static double Curve(double a, double l2)
        {
            var l1Lim = 1.25 / (a - 2.75);
            var l2Lim = a * l1Lim / 2;
            return l2 >= l2Lim ? l1Lim : l1Lim + (1 - l1Lim) * Math.Pow(1 - l2 / l2Lim, 0.185 * Math.Pow(a, 1.785));
        }

        if (Curve(8, lambda2) >= lambda1)
        {
            return 8;
        }

        if (Curve(4.45, lambda2) <= lambda1)
        {
            return 4.45;
        }

        var (lo, hi) = (4.45, 8.0);
        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2;
            (lo, hi) = Curve(mid, lambda2) > lambda1 ? (mid, hi) : (lo, mid);
        }

        return (lo + hi) / 2;
    }

    /// <summary>ω da Tabela 6.3 para a largura efetiva <paramref name="b"/> da alma do pilar.</summary>
    private static double Omega(ColumnSide c, double avc, double b)
    {
        var w1 = 1 / Math.Sqrt(1 + 1.3 * Math.Pow(b * c.Web / avc, 2));
        var w2 = 1 / Math.Sqrt(1 + 5.2 * Math.Pow(b * c.Web / avc, 2));
        return c.Beta switch
        {
            <= 0.5 => 1,
            < 1 => w1 + 2 * (1 - c.Beta) * (1 - w1),
            <= 1 => w1,
            < 2 => w1 + (c.Beta - 1) * (w2 - w1),
            _ => w2,
        };
    }

    /// <summary>Calcula M_j,Rd e monta a trilha; com <paramref name="moment"/> (M_Sd, kN·m) põe o veredito.</summary>
    /// <param name="axial">N_Sd da viga (kN, tração positiva), com o momento.</param>
    /// <param name="shear">V_Sd da viga (kN), com o momento.</param>
    public static Result Resistance(Joint j, double? moment = null, double axial = 0, double shear = 0)
    {
        ArgumentNullException.ThrowIfNull(j);
        var rows = j.Rows.Where(y => y < j.Depth / 2).OrderBy(y => y).ToArray();
        if (rows.Length == 0)
        {
            throw new ArgumentException("Nenhuma linha de parafusos na metade tracionada da viga.");
        }

        var n = rows.Length;
        var bolts = 2 * j.BoltTension; // duas colunas por linha
        var ew = j.HeadWidth / 4;
        var w = j.Gauge;
        var ep = (j.PlateWidth - w) / 2;
        var levers = rows.Select(y => j.Depth - j.BeamFlange / 2 - y).ToArray();

        // Chapa: m e e da parte abaixo da mesa (Tabela 6.6) e o α da primeira linha abaixo dela.
        var mp = (w - j.BeamWeb) / 2 - 0.8 * j.WebWeld;
        var np = Math.Min(ep, 1.25 * mp);
        var first = Array.FindIndex(rows, y => y > j.BeamFlange);
        var alphaP = first < 0 ? 0 : Alpha(mp / (mp + ep), (rows[first] - j.BeamFlange - 0.8 * j.FlangeWeld) / (mp + ep));
        if (!(mp > 0) || !(ep > 0))
        {
            throw new ArgumentException("O gabarito dos parafusos não cabe entre a alma da viga e as bordas da chapa.");
        }

        TStub Plate(double nc, double cp, double count) => new(nc, cp, mp, np, ew, j.PlateThickness, j.PlateFy, count * bolts);

        // Linha sozinha na chapa.
        TStub PlateAlone(int r)
        {
            var y = rows[r];
            if (y < 0)
            {
                var mx = -y - 0.8 * j.FlangeWeld;
                var ex = j.Extension + y;
                if (!(mx > 0) || !(ex > 0))
                {
                    throw new ArgumentException("Linha da parte estendida fora da chapa ou sobre a solda da mesa.");
                }

                var cp = Math.Min(2 * Math.PI * mx, Math.Min(Math.PI * mx + w, Math.PI * mx + 2 * ep));
                var nc = Math.Min(Math.Min(4 * mx + 1.25 * ex, ep + 2 * mx + 0.625 * ex), Math.Min(0.5 * j.PlateWidth, 0.5 * w + 2 * mx + 0.625 * ex));
                return new TStub(nc, cp, mx, Math.Min(ex, 1.25 * mx), ew, j.PlateThickness, j.PlateFy, bolts);
            }

            return r == first ? Plate(alphaP * mp, 2 * Math.PI * mp, 1) : Plate(4 * mp + 1.25 * ep, 2 * Math.PI * mp, 1);
        }

        // Grupo i..k abaixo da mesa (a mesa separa a parte estendida).
        TStub PlateGroup(int i, int k)
        {
            var (nc, cp) = (0.0, 0.0);
            for (var r = i; r <= k; r++)
            {
                double Pitch() => r == i ? rows[i + 1] - rows[i] : r == k ? rows[k] - rows[k - 1] : (rows[r + 1] - rows[r - 1]) / 2;
                var p = Pitch();
                if (r == i && r == first)
                {
                    (nc, cp) = (nc + 0.5 * p + alphaP * mp - (2 * mp + 0.625 * ep), cp + Math.PI * mp + p);
                }
                else if (r == i || r == k)
                {
                    (nc, cp) = (nc + 2 * mp + 0.625 * ep + 0.5 * p, cp + Math.PI * mp + p);
                }
                else
                {
                    (nc, cp) = (nc + p, cp + 2 * p);
                }
            }

            return Plate(nc, cp, k - i + 1);
        }

        // Pilar: m, e, n da mesa; enrijecedor de tração na altura da mesa da viga divide as linhas em zonas.
        var c = j.Column;
        double mc = 0, nCol = 0, avc = 0, ec = 0;
        var alphaC = new double[n];
        var zone = new int[n];
        var adjacent = new bool[n];
        if (c is not null)
        {
            mc = (w - c.Web) / 2 - 0.8 * c.Root;
            ec = (c.Width - w) / 2;
            nCol = Math.Min(Math.Min(ec, ep), 1.25 * mc);
            if (!(mc > 0) || !(ec > 0))
            {
                throw new ArgumentException("O gabarito dos parafusos não cabe entre a alma e as bordas da mesa do pilar.");
            }

            var area = 2 * c.Width * c.Flange + (c.Depth - 2 * c.Flange) * c.Web + (4 - Math.PI) * c.Root * c.Root;
            avc = area - 2 * c.Width * c.Flange + (c.Web + 2 * c.Root) * c.Flange;
            if (c.TensionStiffener)
            {
                var s = j.BeamFlange / 2; // centro da mesa tracionada da viga
                for (var r = 0; r < n; r++)
                {
                    zone[r] = rows[r] < s ? 0 : 1;
                }

                foreach (var r in new[] { Array.FindLastIndex(rows, y => y < s), Array.FindIndex(rows, y => y >= s) }.Where(r => r >= 0))
                {
                    adjacent[r] = true;
                    var m2 = Math.Abs(rows[r] - s) - c.StiffenerThickness / 2 - 0.8 * c.StiffenerWeld;
                    alphaC[r] = Alpha(mc / (mc + ec), Math.Max(m2, 0) / (mc + ec));
                }
            }
        }

        TStub Col(double nc, double cp, double count) => new(nc, cp, mc, nCol, ew, c!.Flange, c.Fy, count * bolts);

        double Web(double length) => Omega(c!, avc, length) * length * c!.Web * c.Fy / j.GammaM0;

        TStub ColumnAlone(int r) => adjacent[r] ? Col(alphaC[r] * mc, 2 * Math.PI * mc, 1) : Col(4 * mc + 1.25 * ec, 2 * Math.PI * mc, 1);

        TStub ColumnGroup(int i, int k)
        {
            var (nc, cp) = (0.0, 0.0);
            for (var r = i; r <= k; r++)
            {
                var p = r == i ? rows[i + 1] - rows[i] : r == k ? rows[k] - rows[k - 1] : (rows[r + 1] - rows[r - 1]) / 2;
                if ((r == i || r == k) && adjacent[r])
                {
                    (nc, cp) = (nc + 0.5 * p + alphaC[r] * mc - (2 * mc + 0.625 * ec), cp + Math.PI * mc + p);
                }
                else if (r == i || r == k)
                {
                    (nc, cp) = (nc + 2 * mc + 0.625 * ec + 0.5 * p, cp + Math.PI * mc + p);
                }
                else
                {
                    (nc, cp) = (nc + p, cp + 2 * p);
                }
            }

            return Col(nc, cp, k - i + 1);
        }

        var root = new CalcStep
        {
            Id = Prefix,
            Title = "Momento resistente pelo método dos componentes",
            Norm = new NormReference("EN 1993-1-8", "2005", "6.2.7"),
            Books = new[] { new BookReference("sci-p398", "seção 2 e exemplo C.1") },
        };

        var forces = new double[n];
        for (var r = 0; r < n; r++)
        {
            var parts = new List<(string Name, double F)>();
            var plate = Resist(PlateAlone(r), j.GammaM0);
            parts.Add(($"chapa à flexão, {Modes[plate.Mode]}", plate.F));
            if (rows[r] > j.BeamFlange)
            {
                parts.Add(("alma da viga à tração", plate.Length * j.BeamWeb * j.BeamFy / j.GammaM0));
            }

            if (c is not null)
            {
                var flange = Resist(ColumnAlone(r), j.GammaM0);
                parts.Add(($"mesa do pilar à flexão, {Modes[flange.Mode]}", flange.F));
                if (!adjacent[r])
                {
                    parts.Add(("alma do pilar à tração", Web(flange.Length)));
                }

                for (var i = r - 1; i >= 0 && zone[i] == zone[r]; i--)
                {
                    var g = Resist(ColumnGroup(i, r), j.GammaM0);
                    var above = forces.Skip(i).Take(r - i).Sum();
                    parts.Add(($"pilar com as linhas {i + 1} a {r + 1}, {Modes[g.Mode]}", Math.Min(g.F, Web(g.Length)) - above));
                }
            }

            for (var i = r - 1; i >= 0 && rows[i] > j.BeamFlange && rows[r] > j.BeamFlange; i--)
            {
                var g = Resist(PlateGroup(i, r), j.GammaM0);
                parts.Add(($"chapa com as linhas {i + 1} a {r + 1}, {Modes[g.Mode]}", g.F - forces.Skip(i).Take(r - i).Sum()));
            }

            // 6.2.7.2(9): linha de cima acima de 1,9·F_t,Rd limita as de baixo pela distribuição triangular.
            for (var x = 0; x < r; x++)
            {
                if (forces[x] > 1.9 * j.BoltTension)
                {
                    parts.Add(($"triangular pela linha {x + 1}", forces[x] * levers[r] / levers[x]));
                }
            }

            var governing = parts.MinBy(p => p.F);
            forces[r] = Math.Max(governing.F, 0);
            root.Add(new CalcStep
            {
                Id = $"{Prefix}.linha{r + 1}",
                Title = $"Linha {r + 1} tracionada (h = {levers[r] * 1000:F0} mm): F_tr,Rd",
                Formula = "menor resistência da linha sozinha e em grupo, menos as linhas de cima",
                Symbols = parts.Select(p => new TrailSymbol("F", p.F, "kN", p.Name)).ToArray(),
                Value = forces[r],
                Unit = "kN",
                Norm = new NormReference("EN 1993-1-8", "2005", "6.2.7.2(6)"),
                Comment = $"Governa: {governing.Name}.",
            });
        }

        // Compressão: alma do pilar (ou enrijecedor) e mesa da viga; painel da alma ao cisalhamento com β.
        // Acima de 600 mm de altura (com a mísula) a alma entra com até 20% da força (6.2.6.7(1)): a mesa leva 80%.
        var fcfb = j.BeamMoment / (j.Depth - j.BeamFlange);
        if (j.Depth > 0.6)
        {
            fcfb = Math.Min(fcfb, j.BeamWidth * j.BeamFlange * j.BeamFy / Nbr8800.GammaA1 / 0.8);
        }

        var compression = new List<(string Name, double F)> { ("mesa e alma da viga à compressão", fcfb) };
        if (c is not null)
        {
            var sp = j.PlateThickness + Math.Min(j.PlateThickness, Math.Max(j.Below, 0));
            var beff = j.BeamFlange + 2 * (j.CompressionWeld ?? j.FlangeWeld) + 5 * (c.Flange + c.Root) + sp;
            if (c.CompressionStiffener)
            {
                compression.Add(("enrijecedor e alma do pilar à compressão",
                    (2 * (c.StiffenerWidth - c.Snipe) * c.StiffenerThickness + beff * c.Web) * c.Fy / j.GammaM0));
            }
            else
            {
                var dwc = c.Depth - 2 * (c.Flange + c.Root);
                var lambdaP = 0.932 * Math.Sqrt(beff * dwc * c.Fy / (200e6 * c.Web * c.Web));
                var rho = lambdaP <= 0.72 ? 1 : (lambdaP - 0.2) / (lambdaP * lambdaP);
                var omega = Omega(c, avc, beff);
                // shortcut: k_wc = 1 (compressão do pilar não reduz); ligar com N do pilar quando a ponta o trouxer.
                compression.Add(("alma do pilar à compressão",
                    Math.Min(omega * beff * c.Web * c.Fy / j.GammaM0, omega * rho * beff * c.Web * c.Fy / j.GammaM1)));
            }

            if (c.Beta > 0)
            {
                compression.Add(("painel da alma do pilar ao cisalhamento", 0.9 * c.Fy * avc / (Math.Sqrt(3) * j.GammaM0) / c.Beta));
            }
        }

        var fc = compression.MinBy(x => x.F);
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.compressao",
            Title = "Compressão: F_c,Rd",
            Formula = "menor entre a alma do pilar, a mesa da viga e o painel V_wp,Rd/β",
            Symbols = compression.Select(p => new TrailSymbol("F", p.F, "kN", p.Name)).ToArray(),
            Value = fc.F,
            Unit = "kN",
            Norm = new NormReference("EN 1993-1-8", "2005", "6.2.7.2(7)"),
            Comment = $"Governa: {fc.Name}.",
        });

        // Equilíbrio: corta das linhas de baixo para cima até Σ F_tr,Rd ≤ F_c,Rd.
        var tension = forces.Sum();
        var excess = forces.Sum() - fc.F;
        for (var r = n - 1; r >= 0 && excess > 0; r--)
        {
            var cut = Math.Min(forces[r], excess);
            forces[r] -= cut;
            excess -= cut;
        }

        root.Add(Assembly(j));
        var mj = forces.Zip(levers, (f, h) => f * h).Sum();
        var resistance = new CalcStep
        {
            Id = $"{Prefix}.mj",
            Title = "Momento resistente da ligação M_j,Rd",
            Formula = "M_j,Rd = Σ h_r·F_tr,Rd",
            Symbols = forces.Select((f, r) => new TrailSymbol($"F_t{r + 1}", f, "kN", $"h = {levers[r] * 1000:F0} mm")).ToArray(),
            Value = mj,
            Unit = "kN·m",
            Norm = new NormReference("EN 1993-1-8", "2005", "6.2.7.2(1)"),
            Verdict = moment is { } m ? new TrailVerdict(Math.Abs(m) <= mj, Math.Abs(m) / mj) : null,
        };
        root.Add(resistance);

        // Cortante: linhas fora da zona tracionada com F_v,Rd; as tracionadas com F_v,Rd·0,4/1,4 (Tabela 3.4 com F_t = F_t,Rd).
        var shearRd = double.NaN;
        if (j.BoltShear > 0)
        {
            var pulled = forces.Count(f => f > 1e-9);
            shearRd = 2 * j.BoltShear * (j.Rows.Count - pulled + pulled * 0.4 / 1.4);
            root.Add(new CalcStep
            {
                Id = $"{Prefix}.cortante",
                Title = "Cortante nos parafusos: V_j,Rd",
                Formula = "V_j,Rd = 2·F_v,Rd·(n_livres + n_tracionadas·0,4/1,4)",
                Symbols = new[] { new TrailSymbol("F_v,Rd", j.BoltShear, "kN", "um parafuso: corte ou pressão de contato (6.3.3.3), o menor"), new TrailSymbol("n", pulled, "", "linhas tracionadas") },
                Value = shearRd,
                Unit = "kN",
                Norm = new NormReference("EN 1993-1-8", "2005", "Tabela 3.4"),
                Verdict = moment is null ? null : new TrailVerdict(Math.Abs(shear) <= shearRd, Math.Abs(shear) / shearRd),
            });
        }

        // Normal: acima de 5% de N_pl,Rd da viga soma-se ao momento (6.2.7.1(2) e (3)). shortcut: N_j,Rd à tração só com as
        // linhas deste lado e à compressão 2·F_c,Rd (a favor da segurança); calcular os dois lados juntos se apertar.
        if (j.BeamArea > 0 && moment is { } mm)
        {
            var npl = j.BeamArea * j.BeamFy / j.GammaM0;
            var njRd = axial >= 0 ? tension : 2 * fc.F;
            var relevant = Math.Abs(axial) > 0.05 * npl;
            var u = relevant ? Math.Abs(mm) / mj + Math.Abs(axial) / njRd : Math.Abs(mm) / mj;
            root.Add(new CalcStep
            {
                Id = $"{Prefix}.normal",
                Title = relevant ? "Momento com normal: M/M_j,Rd + N/N_j,Rd" : "Normal abaixo de 5% de N_pl,Rd: só o momento, M/M_j,Rd",
                Formula = "M_Sd/M_j,Rd + N_Sd/N_j,Rd ≤ 1",
                Symbols = new[]
                {
                    new TrailSymbol("N_Sd", axial, "kN", "tração positiva"), new TrailSymbol("N_pl,Rd", npl, "kN", "viga"),
                    new TrailSymbol("N_j,Rd", njRd, "kN", axial >= 0 ? "linhas tracionadas" : "2·F_c,Rd"),
                },
                Value = u,
                Norm = new NormReference("EN 1993-1-8", "2005", "6.2.7.1(3)"),
                Verdict = new TrailVerdict(u <= 1, u),
            });
        }

        // Soldas da viga na chapa como linhas (método elástico): filete numa linha em cada mesa (largura b_f) e dos dois lados
        // da alma entre as mesas; o momento e a tração dão força por comprimento proporcional à distância ao centro, e a
        // cortante fica só na alma. Faltava na conta fechada: o joelho do galpão com carga ×5,5 reprovava pela solda da alma
        // nos elementos finitos e passava aqui (26/12).
        if (j.WeldStrength > 0 && moment is { } mw)
        {
            var lw = j.Depth - 2 * j.BeamFlange;
            var (tf, tw) = (0.7071 * j.FlangeWeld, 0.7071 * j.WebWeld);
            var area = 2 * j.BeamWidth * tf + 2 * lw * tw;
            var inertia = 2 * j.BeamWidth * tf * j.Depth * j.Depth / 4 + 2 * tw * lw * lw * lw / 12;
            var pull = Math.Max(axial, 0) / area;
            var flange = Math.Abs(mw) * j.Depth / 2 / inertia + pull;
            var web = Math.Sqrt(Math.Pow(Math.Abs(mw) * lw / 2 / inertia + pull, 2) + Math.Pow(Math.Abs(shear) / (2 * lw * tw), 2));
            var fwRd = 0.6 * j.WeldStrength / Nbr8800.GammaA2;
            var u = Math.Max(flange, web) / fwRd;
            root.Add(new CalcStep
            {
                Id = $"{Prefix}.solda",
                Title = flange >= web ? "Soldas da viga na chapa: filete da mesa" : "Soldas da viga na chapa: filete da alma (com a cortante)",
                Formula = "σ = M·y/I_w + N/A_w; τ = V/(2·L_alma·a_w); √(σ² + τ²) ≤ 0,6·f_w/γ_w2",
                Symbols = new[]
                {
                    new TrailSymbol("I_w", inertia, "m⁴", "linhas de solda pela garganta"), new TrailSymbol("σ_mesa", flange, "kN/m²", ""),
                    new TrailSymbol("σ_alma", web, "kN/m²", "resultante com τ"), new TrailSymbol("f_w,Rd", fwRd, "kN/m²", ""),
                },
                Value = u,
                Norm = new NormReference("NBR 8800", "2024", "6.2.5.1, Tabela 8"),
                Verdict = new TrailVerdict(u <= 1, u),
            });
        }

        // Rigidez inicial (6.3, Tabela 6.11): por linha k_eff,r = 1/Σ(1/k_i,r) com a alma do pilar à tração (k₃), a mesa
        // do pilar (k₄), a chapa (k₅) e os parafusos (k₁₀); depois z_eq, k_eq (6.3.3.1) e S = E·z_eq²/Σ(1/k) com o painel
        // (k₁) e a alma comprimida (k₂). Enrijecedor tira k₂ e o k₃ das linhas junto dele; sem pilar (cumeeira), a outra
        // chapa entra no lugar da mesa do pilar.
        // shortcut: ℓ_eff de cada linha sozinha (a norma pede o menor, sozinha ou em grupo); trocar se a rigidez dos
        // grupos fizer diferença na mola.
        const double e = 200e6;
        var d = j.BoltDiameter > 0 ? j.BoltDiameter : j.HeadWidth / 1.65;
        var lb = j.PlateThickness + (c?.Flange ?? j.PlateThickness) + 0.008 + 0.75 * d;
        var kb = 1.6 * 0.75 * Math.PI * d * d / 4 / lb;
        var keff = new double[n];
        for (var r = 0; r < n; r++)
        {
            var plateStub = PlateAlone(r);
            var kp = 0.9 * Math.Min(plateStub.Nc, plateStub.Cp) * Math.Pow(j.PlateThickness, 3) / Math.Pow(plateStub.M, 3);
            var inverse = 1 / kp + 1 / kb;
            if (c is null)
            {
                inverse += 1 / kp;
            }
            else
            {
                var stub = ColumnAlone(r);
                var leff = Math.Min(stub.Nc, stub.Cp);
                inverse += Math.Pow(mc, 3) / (0.9 * leff * Math.Pow(c.Flange, 3));
                if (!adjacent[r])
                {
                    inverse += (c.Depth - 2 * (c.Flange + c.Root)) / (0.7 * leff * c.Web);
                }
            }

            keff[r] = 1 / inverse;
        }

        var zeq = keff.Zip(levers, (k, h) => k * h * h).Sum() / keff.Zip(levers, (k, h) => k * h).Sum();
        var keq = keff.Zip(levers, (k, h) => k * h).Sum() / zeq;
        var flexibility = 1 / keq;
        if (c is not null)
        {
            if (c.Beta > 0)
            {
                var area = 2 * c.Width * c.Flange + (c.Depth - 2 * c.Flange) * c.Web + (4 - Math.PI) * c.Root * c.Root;
                flexibility += c.Beta * zeq / (0.38 * (area - 2 * c.Width * c.Flange + (c.Web + 2 * c.Root) * c.Flange));
            }

            if (!c.CompressionStiffener)
            {
                var sp = j.PlateThickness + Math.Min(j.PlateThickness, Math.Max(j.Below, 0));
                var beffc = j.BeamFlange + 2 * (j.CompressionWeld ?? j.FlangeWeld) + 5 * (c.Flange + c.Root) + sp;
                flexibility += (c.Depth - 2 * (c.Flange + c.Root)) / (0.7 * beffc * c.Web);
            }
        }

        return new Result(forces, levers, fc.F, mj, Parts.Close(root), e * zeq * zeq / flexibility, tension, shearRd);
    }

    /// <summary>
    /// Limites de montagem da chapa: espaçamento entre linhas e o gabarito (NBR 8800, 6.3.9), distância às bordas
    /// (6.3.11, Tabela 16) e folga da arruela até o pé das soldas das mesas e da alma (metade do diâmetro externo da
    /// arruela da ISO 7089), para a porca assentar e a chave girar.
    /// </summary>
    private static CalcStep Assembly(Joint j)
    {
        var d = j.BoltDiameter > 0 ? j.BoltDiameter : j.HeadWidth / 1.65;
        var all = j.Rows.OrderBy(y => y).ToArray();
        var minS = Nbr8800Connections.MinSpacing(d);
        var minE = Nbr8800Connections.MinEdgeDistance(d);
        var washer = Washer(d) / 2;
        var step = new CalcStep { Id = $"{Prefix}.montagem", Title = "Montagem: espaçamentos, bordas e folga da arruela" };
        var pitch = all.Zip(all.Skip(1), (a, b) => b - a).DefaultIfEmpty(double.PositiveInfinity).Min();
        if (all.Length > 1)
        {
            step.Add(Parts.Geometry($"{Prefix}.montagem", "espacamento", "Menor distância entre linhas", "p ≥ 2,7·d_b", pitch, minS, true, "6.3.9"));
        }

        step.Add(Parts.Geometry($"{Prefix}.montagem", "gabarito", "Gabarito", "g ≥ 2,7·d_b", j.Gauge, minS, true, "6.3.9"));
        var edge = Math.Min(Math.Min(j.Extension + all[0], j.Depth + j.Below - all[^1]), (j.PlateWidth - j.Gauge) / 2);
        step.Add(Parts.Geometry($"{Prefix}.montagem", "borda", "Menor distância do furo à borda da chapa", "e ≥ e_mín (Tabela 16)", edge, minE, true, "6.3.11"));
        // Do eixo do parafuso ao pé da solda mais próxima: mesas (tracionada, comprimida ou da mísula) e alma.
        var weldB = j.CompressionWeld ?? j.FlangeWeld;
        var clear = all.Select(y => y < 0 ? -y - j.FlangeWeld
                : y > j.Depth ? y - j.Depth - weldB
                : Math.Min(y - j.BeamFlange - j.FlangeWeld, j.Depth - j.BeamFlange - y - weldB))
            .Append((j.Gauge - j.BeamWeb) / 2 - j.WebWeld)
            .Min();
        step.Add(new CalcStep
        {
            Id = $"{Prefix}.montagem.arruela",
            Title = "Folga da arruela até o pé da solda",
            Formula = "c ≥ d_arruela/2 (ISO 7089)",
            Symbols = new[] { new TrailSymbol("mínimo", washer, "m", "limite") },
            Value = clear,
            Unit = "m",
            Verdict = new TrailVerdict(clear >= washer - 1e-9, washer / Math.Max(clear, 1e-9)),
        });
        return step;
    }

    /// <summary>Diâmetro externo da arruela lisa da ISO 7089 (m); fora da tabela, 2·d.</summary>
    internal static double Washer(double d) =>
        new (double D, double W)[] { (0.012, 0.024), (0.016, 0.030), (0.020, 0.037), (0.022, 0.039), (0.024, 0.044), (0.027, 0.050), (0.030, 0.056), (0.036, 0.066) }
            .Where(x => Math.Abs(x.D - d) < 5e-4).Select(x => x.W).DefaultIfEmpty(2 * d).First();

    /// <summary>Modelos prontos verificados aqui, além dos elementos finitos.</summary>
    internal static readonly string[] Templates =
        { nameof(ClassicTemplates.ExtendedEndPlate), nameof(ClassicTemplates.HaunchedKnee), nameof(ClassicTemplates.ApexHaunch) };

    /// <summary>
    /// Verifica a chapa estendida, o joelho com mísula (na mesa do pilar) e a cumeeira com mísula por <see cref="Resistance"/>
    /// em todas as combinações últimas, com o lado tracionado pelo sinal do momento de eixo forte na ponta da viga; devolve
    /// o passo da combinação de maior aproveitamento, ou nulo quando o modelo pronto não se mede aqui (joelho na alma,
    /// viga deitada, sem combinação).
    /// </summary>
    public static CalcStep? Governing(StructuralModel model, IDesignForces forces, GenericConnection g)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(g);
        if (g.Template is not { } t || !Templates.Contains(t) || (t != nameof(ClassicTemplates.ApexHaunch) && g.Face != SupportFace.ColumnFlange))
        {
            return null;
        }

        var beam = model.Members.FirstOrDefault(m => m.Id == g.SupportedMember);
        if (beam is null || beam.Section.AxisOnLocalY == SectionAxis.Y || (beam.Start.Id != g.Node && beam.End.Id != g.Node))
        {
            return null;
        }

        // Pilar interno com viga rígida na outra mesa: o painel da alma leva os dois momentos, β = |1 − M_b2/M_b1| ≤ 2
        // (EN 1993-1-8, 5.3(9)) na mesma combinação (achado da ponte OpenSees, 22/12: com β = 1 o colapso ficava a 0,74 da
        // norma no joelho com mísula dos dois lados).
        var other = model.Connections.OfType<GenericConnection>().FirstOrDefault(o => o.Id != g.Id && o.Node == g.Node
            && o.SupportingMember == g.SupportingMember && o.Face == SupportFace.ColumnFlange && o.SupportedMember != g.SupportedMember
            && o.Template is { } ot && ConnectionGenerator.RigidTemplates.Contains(ot));
        var partner = other is null ? null : model.Members.FirstOrDefault(m => m.Id == other.SupportedMember && (m.Start.Id == g.Node || m.End.Id == g.Node));
        var axis = Axis(beam, 1);
        double Applied(Member m, SectionForces f) => -(m.Start.Id == g.Node ? 1 : -1) * f.My * Dot(Axis(m, 1), axis);
        double Beta(string combination, SectionForces f)
        {
            if (partner is null || forces.Stations(partner.Id, combination) is not { Count: > 0 } ps)
            {
                return 1;
            }

            var m1 = Applied(beam, f);
            var m2 = Applied(partner, partner.Start.Id == g.Node ? ps[0] : ps[^1]);
            return Math.Abs(m1) < 1e-9 ? 1 : Math.Min(2, Math.Abs(1 + m2 / m1));
        }

        var sides = new Dictionary<(bool, double), (Result? R, string? Why)>();
        Joint Of(bool top, double beta) => From(model, g, top) is var j && j.Column is { } col && beta != 1 ? j with { Column = col with { Beta = beta } } : From(model, g, top);
        (Result? R, string? Why) Side(bool top, double beta)
        {
            beta = Math.Round(beta, 3);
            if (!sides.TryGetValue((top, beta), out var x))
            {
                try
                {
                    x = (Resistance(Of(top, beta)), null);
                }
                catch (ArgumentException e)
                {
                    x = (null, e.Message);
                }

                sides[(top, beta)] = x;
            }

            return x;
        }

        // Força mínima (NBR 8800:2024, 6.1.5.2): N e a cortante sobem como nas cargas da malha.
        var k = MinimumForce.Scale(model, forces, beam, SpliceDesign.LargestForce(model, forces, g, beam));
        // My positivo traciona a face −z (de baixo) da viga em pé.
        var worst = forces.Combinations.Where(x => x.Ultimate)
            .Select(x => (x.Name, Stations: forces.Stations(beam.Id, x.Name)))
            .Where(x => x.Stations.Count > 0)
            .Select(x => (x.Name, F: beam.Start.Id == g.Node ? x.Stations[0] : x.Stations[^1]))
            .Select(x => (x.Name, M: x.F.My, N: x.F.N * k, V: x.F.Vz * k, Beta: Math.Round(Beta(x.Name, x.F), 3)))
            .Select(x => (x.Name, x.M, x.N, x.V, x.Beta, Side: Side(x.M < 0, x.Beta)))
            .Select(x => (x.Name, x.M, x.N, x.V, x.Beta, x.Side, U: x.Side.R is { } r ? Utilization(r, x.M, x.N, x.V) : double.PositiveInfinity))
            .DefaultIfEmpty()
            .MaxBy(x => x.U);
        if (worst.Name is null)
        {
            return null;
        }

        var tension = worst.M < 0 ? "mesa de cima tracionada" : "mesa de baixo tracionada";
        if (worst.Side.R is not { } governing)
        {
            return new CalcStep
            {
                Id = Prefix,
                Title = $"Momento resistente pelo método dos componentes ({worst.Name}, {tension})",
                Comment = worst.Side.Why,
                Value = Math.Abs(worst.M),
                Unit = "kN·m",
                Verdict = new TrailVerdict(false, 1),
            };
        }

        var step = Resistance(Of(worst.M < 0, worst.Beta), worst.M, worst.N, worst.V).Trail;
        step.Title = $"Momento resistente pelo método dos componentes ({worst.Name}, {tension}, M_Sd = {Math.Abs(worst.M):F1} kN·m{(partner is null ? "" : $", β = {worst.Beta:F2}")})";
        return step;
    }

    private static double[] Axis(Member m, int row)
    {
        var a = m.LocalAxes();
        return [a[row, 0], a[row, 1], a[row, 2]];
    }

    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

    /// <summary>Maior aproveitamento de <paramref name="r"/> com o momento, a normal (somada acima de 5% de N_pl, a favor: sempre) e a cortante.</summary>
    private static double Utilization(Result r, double m, double n, double v) => Math.Max(
        Math.Abs(m) / r.Moment + (n == 0 ? 0 : Math.Abs(n) / (n > 0 ? r.Tension : 2 * r.Compression)),
        double.IsNaN(r.Shear) ? 0 : Math.Abs(v) / r.Shear);

    /// <summary>
    /// Lê a ligação para <see cref="Resistance"/>: a chapa de extremidade da viga (a primeira chapa no plano y–z dela), as
    /// linhas dos parafusos que a atravessam, medidas no plano da chapa a partir da face externa da mesa tracionada, e o
    /// pilar com os enrijecedores; na cumeeira, sem pilar. F_t,Rd do parafuso pela NBR 8800, 6.3.3.1.
    /// </summary>
    internal static Joint From(StructuralModel model, GenericConnection g, bool topTension)
    {
        g = ConnectionOperations.Prepared(model, g);
        var beam = model.Members.First(m => m.Id == g.SupportedMember);
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n) ?? throw new ArgumentException($"A barra {m.Id} precisa de perfil I de catálogo.");
        var (h, bf, tf, tw) = (D(beam, "d"), D(beam, "bf"), D(beam, "tf"), D(beam, "tw"));
        var plate = g.Operations.OfType<PlateOperation>().FirstOrDefault(p => p.At.Member == beam.Id && p.At.Plane == PartPlane.YZ)
            ?? throw new ArgumentException("Sem chapa de extremidade na viga.");
        var pf = ConnectionGeometry.Frame(model, g.Node, plate.At);
        var bfr = ConnectionGeometry.Frame(model, g.Node, new PartPlacement(beam.Id, 0, 0, 0, PartPlane.XZ));
        double V(Vector3 q) => Vector3.Dot(q - pf.Origin, pf.V);
        double Face(double z)
        {
            // A face da viga (linha z = cte ao longo do eixo) cortada pelo plano da chapa, em v da chapa.
            var q0 = bfr.Origin + bfr.V * z;
            var s = Vector3.Dot(pf.Origin - q0, pf.N) / Vector3.Dot(bfr.U, pf.N);
            return V(q0 + bfr.U * s);
        }

        var (maxV, minV) = (plate.Outline.Max(q => q.V), plate.Outline.Min(q => q.V));
        var (vTop, vBottom) = (Face(h / 2), Face(-h / 2));
        var sign = vTop >= vBottom ? 1.0 : -1.0;
        (vTop, vBottom, maxV, minV) = sign > 0 ? (vTop, vBottom, maxV, minV) : (-vTop, -vBottom, -minV, -maxV);
        // shortcut: a mísula sai do contorno da chapa, que passa 25 mm da mesa da mísula nos modelos prontos.
        vBottom = Math.Min(vBottom, minV + 0.025);

        var boltOps = g.Operations.OfType<BoltOperation>().Where(b => b.Parts.Contains(plate.Id)).ToList();
        if (boltOps.Count == 0 || boltOps.Any(b => b.Layout.Columns != 2))
        {
            throw new ArgumentException("A chapa precisa de parafusos em duas colunas.");
        }

        var layout = boltOps[0].Layout;
        var rowsV = boltOps.SelectMany(b =>
        {
            var f = ConnectionGeometry.Frame(model, g.Node, b.At);
            return Enumerable.Range(0, b.Layout.Rows).Select(i => sign * V(f.Origin + f.V * ((i - (b.Layout.Rows - 1) / 2.0) * b.Layout.Pitch)));
        }).ToList();
        var plateWelds = g.Operations.OfType<WeldOperation>().Where(w => w.Part == plate.Id).Select(w => w.Weld).ToList();
        var welds = plateWelds.Select(w => w.Leg).DefaultIfEmpty(0.006).ToList();
        var steel = ConnectionMaterials.Steel(plate.Steel);
        var beamSteel = ConnectionMaterials.Steel(beam.Material);
        var bolt = Nbr8800Connections.BoltTension(layout.Diameter, ConnectionMaterials.Bolt(layout.Grade)).Resistance;

        ColumnSide? column = null;
        if (g.Template != nameof(ClassicTemplates.ApexHaunch))
        {
            var support = model.Members.First(m => m.Id == g.SupportingMember);
            var fy = ConnectionMaterials.Steel(support.Material).Fy;
            // shortcut: enrijecedor no pilar conta nas duas mesas da viga (os modelos prontos põem os dois, ou a chapa
            // de topo no lugar do de cima); ler a posição quando houver modelo com um só.
            var stiffener = g.Operations.OfType<StiffenerOperation>().Where(x => x.Member == support.Id).MaxBy(x => x.Thickness);
            var (cb, ctw) = (D(support, "bf"), D(support, "tw"));
            column = new ColumnSide(D(support, "d"), cb, D(support, "tf"), ctw, ConnectionChecks.Dimension(support, "r") ?? 0, fy,
                stiffener is not null, stiffener is not null, (cb - ctw) / 2, stiffener?.Thickness ?? 0, stiffener?.Chamfer ?? 0.015);
        }

        // Cortante por parafuso: o corte ou a pressão de contato na chapa e na mesa do pilar (6.3.3.3; EN 1993-1-8,
        // Tabela 6.1, componente 12), o menor. Faltava a pressão de contato (revisão dos modos de falha, 26/12). A distância
        // livre é a menor entre linhas e, na chapa, até a borda de cima ou de baixo, nos dois sentidos da cortante.
        double BoltShearOrBearing()
        {
            var hole = Nbr8800Connections.Hole(layout.Diameter, HoleKind.Standard).Width;
            var sorted = rowsV.Order().ToList();
            var gap = sorted.Zip(sorted.Skip(1), (a, b) => b - a).DefaultIfEmpty(double.MaxValue).Min() - hole;
            var edge = Math.Min(maxV - sorted[^1], sorted[0] - minV) - hole / 2;
            var rd = Math.Min(Nbr8800Connections.BoltShear(layout.Diameter, ConnectionMaterials.Bolt(layout.Grade), layout.ThreadsInShearPlane).Resistance,
                Nbr8800Connections.Bearing(Math.Min(gap, edge), layout.Diameter, plate.Thickness, steel).Resistance);
            if (column is { } col)
            {
                var support = model.Members.First(m => m.Id == g.SupportingMember);
                rd = Math.Min(rd, Nbr8800Connections.Bearing(gap, layout.Diameter, col.Flange, ConnectionMaterials.Steel(support.Material)).Resistance);
            }

            return rd;
        }

        var width = plate.Outline.Max(q => q.U) - plate.Outline.Min(q => q.U);
        var depth = vTop - vBottom;
        // Mísula: M_c,Rd da seção com a mísula, de altura h_b na chapa, sem a mesa intermediária (SCI P398, 2013, passo 2,
        // F_c,fb,Rd). Com o M_c,Rd da viga sem mísula sobre a altura da mísula, o joelho do galpão de 12 × 18 m com momento
        // invertido parava em 1,01 em toda a escada (26/12).
        var hb = Math.Max(h, depth);
        var zx = bf * tf * (hb - tf) + tw * (hb - 2 * tf) * (hb - 2 * tf) / 4;
        var rows = rowsV.Select(v => topTension ? vTop - v : v - vBottom).ToList();
        return new Joint(depth, bf, tf, tw, beamSteel.Fy, zx * beamSteel.Fy / Nbr8800.GammaA1, width, plate.Thickness, steel.Fy,
            topTension ? maxV - vTop : vBottom - minV, topTension ? vBottom - minV : maxV - vTop, welds.Max(), welds.Min(),
            layout.Gauge, bolt, 1.65 * layout.Diameter, rows, column, BoltDiameter: layout.Diameter,
            BoltShear: BoltShearOrBearing(),
            BeamArea: 2 * bf * tf + (h - 2 * tf) * tw, WeldStrength: plateWelds.Select(w => w.ElectrodeStrength).DefaultIfEmpty(0).Min()); // d_w ≈ 1,65·d (cabeça sextavada, nos cantos)
    }
}
