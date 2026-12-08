using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Seção efetiva de U ou Z (simples ou enrijecido) na flexão em relação ao eixo de maior inércia.</summary>
/// <param name="Inertia">I_ef em relação à linha neutra efetiva (m⁴).</param>
/// <param name="NeutralAxis">Linha neutra a partir da linha média da mesa tracionada (m).</param>
/// <param name="Modulus">W_ef da fibra que atinge a tensão de referência primeiro (m³).</param>
/// <param name="CompressionModulus">W_c,ef da fibra comprimida (m³).</param>
/// <param name="Trail">Trilha.</param>
public sealed record EffectiveSection(double Inertia, double NeutralAxis, double Modulus, double CompressionModulus, CalcStep Trail);

/// <summary>
/// Método da largura efetiva da NBR 14762:2010 (9.2.2 e 9.2.3) para U e Z simples ou enrijecidos fletidos em relação
/// ao eixo de maior inércia, pela linha média e com cantos retos: mesa comprimida com enrijecedor de borda (9.2.3) ou
/// livre (Tabela 6, caso a), alma sob gradiente de tensões (Tabela 5, casos b a d), partes tracionadas efetivas e
/// linha neutra por aproximações sucessivas. Unidades: kN e m.
/// </summary>
public static class Nbr14762EffectiveWidth
{
    /// <summary>Largura efetiva de 9.2.2.1: b·(1 − 0,22/λp)/λp para λp &gt; 0,673, λp = (b/t)/(0,95·√(k·E/σ)).</summary>
    public static double Width(double b, double t, double k, double sigma, double e = 200e6)
    {
        var lp = b / t / (0.95 * Math.Sqrt(k * e / sigma));
        return lp <= 0.673 ? b : b * (1 - 0.22 / lp) / lp;
    }

    /// <summary>k de elemento AA sob gradiente (Tabela 5, casos b a d): 4 + 2·(1 − ψ) + 2·(1 − ψ)³, ψ = σ2/σ1.</summary>
    public static double WebCoefficient(double psi) => 4 + 2 * (1 - psi) + 2 * Math.Pow(1 - psi, 3);

    /// <summary>
    /// Seção efetiva sob flexão com tensão <paramref name="sigma"/> na fibra mais solicitada (f_y para o escoamento,
    /// χ_FLT·f_y na fibra comprimida para a FLT).
    /// </summary>
    /// <param name="web">b_w (linha média).</param>
    /// <param name="flange">b_f.</param>
    /// <param name="lip">D (0 para perfil sem enrijecedor).</param>
    /// <param name="t">Espessura.</param>
    /// <param name="sigma">Tensão de referência (kN/m²).</param>
    /// <param name="compressionFiber">Verdadeiro para aplicar σ na fibra comprimida (FLT); falso para a fibra mais afastada (escoamento).</param>
    /// <param name="e">E.</param>
    public static EffectiveSection ChannelBending(double web, double flange, double lip, double t, double sigma, bool compressionFiber = false, double e = 200e6)
    {
        Nbr8800.Positive(web, flange, t, sigma);
        var zna = web / 2;
        double flangeEff = flange, lipEff = lip, webRemovedTop = 0, webRemovedBottom = 0, kFlange = 0, ratio = 1;
        for (var it = 0; it < 100; it++)
        {
            var top = web - zna;
            var sTop = compressionFiber ? sigma : sigma * top / Math.Max(top, zna);

            // Mesa comprimida (z = b_w), tensão uniforme s_top.
            if (lip > 0)
            {
                var lp0 = flange / t / (0.623 * Math.Sqrt(e / sTop));
                var lipFull = Width(lip, t, 0.43, sTop, e);
                if (lp0 <= 0.673)
                {
                    flangeEff = flange;
                    lipEff = lipFull;
                    ratio = 1;
                    kFlange = 4;
                }
                else
                {
                    var iS = t * lip * lip * lip / 12;
                    var iA = Math.Min(399 * Math.Pow(t, 4) * Math.Pow(Math.Max(0, 0.487 * lp0 - 0.328), 3), Math.Pow(t, 4) * (56 * lp0 + 5));
                    ratio = iA <= 0 ? 1 : Math.Min(1, iS / iA);
                    var n = Math.Max(1.0 / 3, 0.582 - 0.122 * lp0);
                    var dOverB = lip / flange;
                    if (dOverB > 0.8) throw new NotSupportedException("D/b acima de 0,8: fora de 9.2.3.");
                    kFlange = Math.Min(4, (dOverB <= 0.25 ? 3.57 : 4.82 - 5 * dOverB) * Math.Pow(ratio, n) + 0.43);
                    flangeEff = Width(flange, t, kFlange, sTop, e);
                    lipEff = Math.Min(lipFull, ratio * lipFull);
                }
            }
            else
            {
                kFlange = 0.43;
                flangeEff = Width(flange, t, 0.43, sTop, e);
                lipEff = 0;
            }

            // Alma: σ1 no topo, σ2 na base (tração negativa).
            var psi = -zna / top;
            var k = WebCoefficient(psi);
            var bef = Width(web, t, k, sTop, e);
            var bef1 = bef / (3 - psi);
            var bef2 = psi <= -0.236 ? 0.5 * bef : bef - bef1;
            var bc = top;
            if (bef1 + bef2 >= bc)
            {
                webRemovedTop = webRemovedBottom = 0;
            }
            else
            {
                webRemovedTop = web - bef1;       // trecho não efetivo de z = zna + bef2 até z = web − bef1
                webRemovedBottom = zna + bef2;
            }

            // Propriedades da seção efetiva (z a partir da mesa tracionada).
            var parts = new List<(double A, double Z, double I)>
            {
                (flange * t, 0, 0),                                  // mesa tracionada
                (flangeEff * t, web, 0),                             // mesa comprimida efetiva
                (web * t, web / 2, t * Math.Pow(web, 3) / 12),        // alma inteira
            };
            if (lip > 0)
            {
                parts.Add((lip * t, lip / 2, t * Math.Pow(lip, 3) / 12));                 // enrijecedor tracionado
                parts.Add((lipEff * t, web - lipEff / 2, t * Math.Pow(lipEff, 3) / 12));  // enrijecedor comprimido efetivo
            }

            if (webRemovedTop > webRemovedBottom)
            {
                var h = webRemovedTop - webRemovedBottom;
                parts.Add((-h * t, (webRemovedTop + webRemovedBottom) / 2, -t * h * h * h / 12));
            }

            var area = parts.Sum(p => p.A);
            var newZna = parts.Sum(p => p.A * p.Z) / area;
            if (Math.Abs(newZna - zna) < 1e-10)
            {
                zna = newZna;
                var inertia = parts.Sum(p => p.I + p.A * Math.Pow(p.Z - zna, 2));
                var far = Math.Max(web - zna, zna);
                var step = new CalcStep
                {
                    Id = "nbr14762.mle.flexao",
                    Title = "Seção efetiva pelo método da largura efetiva (flexão)",
                    Formula = "b_ef = b·(1 − 0,22/λp)/λp, λp = (b/t)/(0,95·√(k·E/σ)); alma com k = 4 + 2(1 − ψ) + 2(1 − ψ)³; mesa com enrijecedor de borda por 9.2.3",
                    Symbols = new[]
                    {
                        S("σ", sigma, "kN/m²", compressionFiber ? "na fibra comprimida" : "na fibra mais afastada"), S("ψ", -zna / (web - zna), "", "σ2/σ1 na alma"),
                        S("b_ef,mesa", flangeEff, "m", $"k = {kFlange:0.###}"), S("d_s", lipEff, "m", "enrijecedor efetivo"), S("I_s/I_a", ratio, "", "enrijecedor de borda"),
                        S("z_LN", zna, "m", "linha neutra a partir da mesa tracionada"),
                    },
                    Value = inertia / far,
                    Unit = "m³",
                    Norm = Nbr14762.Ref("9.2.2 e 9.2.3", "Tabelas 5 e 6"),
                };
                return new EffectiveSection(inertia, zna, inertia / far, inertia / (web - zna), step);
            }

            zna = newZna;
        }

        throw new InvalidOperationException("A linha neutra da seção efetiva não convergiu.");
    }

    /// <summary>
    /// Flexão pelo MLE (9.8.2.1-a e 9.8.2.2-a): min(W_ef·f_y; χ_FLT·W_c,ef·f_y)/1,10, com W_c,ef calculado sob
    /// σ = χ_FLT·f_y; a distorcional, se houver M_dist, como no MSE.
    /// </summary>
    public static ColdFormedFlexureResult Flexure(double web, double flange, double lip, double t, SteelGrade steel, double? lateralMoment = null, double? distortionalMoment = null, double? moment = null)
    {
        var fy = steel.Fy;
        var yield = ChannelBending(web, flange, lip, t, fy, e: steel.E);
        var root = new CalcStep { Id = "nbr14762.flexao", Title = "Momento fletor resistente de cálculo pelo MLE", Formula = "M_Rd = menor entre 9.8.2.1-a, 9.8.2.2-a e 9.8.2.3", Unit = "kN·m", Norm = Nbr14762.Ref("9.8.2") };
        root.Add(yield.Trail);
        var results = new List<(string, double)> { ("escoamento da seção efetiva", yield.Modulus * fy / 1.10) };

        var wc = GrossModulus(web, flange, lip, t);
        if (lateralMoment is { } me)
        {
            var l0 = Math.Sqrt(wc * fy / me);
            var chi = l0 <= 0.6 ? 1.0 : l0 < 1.336 ? 1.11 * (1 - 0.278 * l0 * l0) : 1 / (l0 * l0);
            var flt = ChannelBending(web, flange, lip, t, chi * fy, compressionFiber: true, e: steel.E);
            results.Add(("FLT", chi * flt.CompressionModulus * fy / 1.10));
            root.Add(new CalcStep
            {
                Id = "nbr14762.flexao.flt",
                Title = "Flambagem lateral com torção (MLE)",
                Formula = "M_Rd = χ_FLT·W_c,ef·f_y/1,10, W_c,ef com σ = χ_FLT·f_y",
                Symbols = new[] { S("M_e", me, "kN·m", "FLT elástica"), S("λ0", l0, "", "esbeltez"), S("χ_FLT", chi, "", "redução"), S("W_c,ef", flt.CompressionModulus, "m³", "módulo efetivo comprimido") },
                Value = results[^1].Item2,
                Unit = "kN·m",
                Norm = Nbr14762.Ref("9.8.2.2-a)"),
            });
        }

        if (distortionalMoment is { } md)
        {
            var ld = Math.Sqrt(wc * fy / md);
            var chi = ld <= 0.673 ? 1.0 : (1 - 0.22 / ld) / ld;
            results.Add(("distorcional", chi * wc * fy / 1.10));
            root.Add(new CalcStep { Id = "nbr14762.flexao.distorcional", Title = "Flambagem distorcional", Value = results[^1].Item2, Unit = "kN·m", Norm = Nbr14762.Ref("9.8.2.3"), Symbols = new[] { S("λ_dist", ld, "", "√(W·f_y/M_dist)"), S("χ_dist", chi, "", "redução") } });
        }

        var (name, value) = results.MinBy(r => r.Item2);
        root.Value = value;
        root.Title += $": governa {name}";
        root.Verdict = moment is { } m ? Nbr8800.Verdict(m, value) : null;
        return new ColdFormedFlexureResult(value, name, root);
    }

    /// <summary>W da seção bruta (linha média, cantos retos) de U ou Z simétrico em relação a x.</summary>
    public static double GrossModulus(double web, double flange, double lip, double t)
    {
        var i = t * Math.Pow(web, 3) / 12 + 2 * flange * t * Math.Pow(web / 2, 2)
            + (lip > 0 ? 2 * (t * Math.Pow(lip, 3) / 12 + lip * t * Math.Pow(web / 2 - lip / 2, 2)) : 0);
        return i / (web / 2);
    }
}
