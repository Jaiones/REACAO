using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Mesas e almas de perfis I e H sob forças transversais localizadas (NBR 8800:2024, 5.7): flexão local da mesa,
/// escoamento local da alma, enrugamento, flambagem lateral da alma, instabilidade por compressão, cisalhamento do painel
/// e enrijecedores. Unidades: kN e m.
/// </summary>
public static class Nbr8800LocalForces
{
    /// <summary>
    /// Flexão local da mesa (5.7.2): F_Rd = 6,25·t_f²·f_y/γ_a1, metade a menos de 10·t_f da extremidade; dispensada
    /// se a força se distribui em largura menor que 0,15·b_f.
    /// </summary>
    public static CalcStep FlangeBending(ISection s, SteelGrade g, double loadWidth, double endDistance, double? force = null)
    {
        if (loadWidth < 0.15 * s.Bf)
            return Info("nbr8800.local.mesa", "Flexão local da mesa: dispensada (largura carregada abaixo de 0,15·b_f)", "5.7.2.1");
        var frd = 6.25 * s.Tf * s.Tf * g.Fy / Nbr8800.GammaA1 * (endDistance < 10 * s.Tf ? 0.5 : 1.0);
        return Step("nbr8800.local.mesa", "Flexão local da mesa", "F_Rd = 6,25·t_f²·f_y/γ_a1 (metade a menos de 10·t_f da extremidade)", frd, endDistance < 10 * s.Tf ? "5.7.2.3" : "5.7.2.2", force);
    }

    /// <summary>
    /// Escoamento local da alma (5.7.3): F_Rd = 1,10·(5k + ℓ_n)·f_y·t_w/γ_a1, ou com 2,5k a até d da extremidade;
    /// k = t_f mais a raiz da solda ou o raio de concordância.
    /// </summary>
    public static CalcStep WebYielding(ISection s, SteelGrade g, double bearingLength, double endDistance, double k, double? force = null)
    {
        Nbr8800.Positive(k);
        var near = endDistance <= s.D;
        var frd = 1.10 * ((near ? 2.5 : 5) * k + bearingLength) * g.Fy * s.Tw / Nbr8800.GammaA1;
        return Step("nbr8800.local.escoamento", "Escoamento local da alma", near ? "F_Rd = 1,10·(2,5k + ℓ_n)·f_y·t_w/γ_a1" : "F_Rd = 1,10·(5k + ℓ_n)·f_y·t_w/γ_a1", frd, near ? "5.7.3.2-b)" : "5.7.3.2-a)", force);
    }

    /// <summary>Enrugamento da alma (5.7.4): expressões de 0,66 (longe da extremidade) e 0,33 (perto) de 5.7.4.2.</summary>
    public static CalcStep WebCrippling(ISection s, SteelGrade g, double bearingLength, double endDistance, double? force = null)
    {
        var tw = s.Tw;
        var tf = s.Tf;
        var root = Math.Sqrt(g.E * g.Fy * tf / tw);
        var ratio = Math.Pow(tw / tf, 1.5);
        double frd;
        string formula, item;
        if (endDistance >= s.D / 2)
        {
            frd = 0.66 * tw * tw / Nbr8800.GammaA1 * (1 + 3 * (bearingLength / s.D) * ratio) * root;
            formula = "F_Rd = 0,66·t_w²/γ_a1·[1 + 3·(ℓ_n/d)·(t_w/t_f)^1,5]·√(E·f_y·t_f/t_w)";
            item = "5.7.4.2-a)";
        }
        else if (bearingLength / s.D <= 0.2)
        {
            frd = 0.33 * tw * tw / Nbr8800.GammaA1 * (1 + 3 * (bearingLength / s.D) * ratio) * root;
            formula = "F_Rd = 0,33·t_w²/γ_a1·[1 + 3·(ℓ_n/d)·(t_w/t_f)^1,5]·√(E·f_y·t_f/t_w)";
            item = "5.7.4.2-b)";
        }
        else
        {
            frd = 0.33 * tw * tw / Nbr8800.GammaA1 * (1 + (4 * bearingLength / s.D - 0.2) * ratio) * root;
            formula = "F_Rd = 0,33·t_w²/γ_a1·[1 + (4·ℓ_n/d − 0,2)·(t_w/t_f)^1,5]·√(E·f_y·t_f/t_w)";
            item = "5.7.4.2-b)";
        }

        return Step("nbr8800.local.enrugamento", "Enrugamento da alma", formula, frd, item, force);
    }

    /// <summary>
    /// Flambagem lateral da alma (5.7.5): com a rotação da mesa carregada impedida, para (h/t_w)/(ℓ/b_f) ≤ 2,30,
    /// F_Rd = C_r·t_w³·t_f/(γ_a1·h²)·[0,94 + 0,37·((h/t_w)/(ℓ/b_f))³]; sem impedimento, até 1,70, com 0,37·(...)³.
    /// C_r = 32·E com M_Sd &lt; M_r e 16·E nos demais casos. Acima dos limites, o estado-limite não ocorre (5.7.5.3).
    /// </summary>
    /// <param name="s">Perfil.</param>
    /// <param name="g">Aço.</param>
    /// <param name="unbracedLength">ℓ, maior comprimento destravado das duas mesas envolvendo a força.</param>
    /// <param name="loadedFlangeRestrained">Rotação da mesa carregada impedida.</param>
    /// <param name="momentBelowYield">M_Sd &lt; M_r na seção da força.</param>
    /// <param name="force">F_Sd (kN).</param>
    public static CalcStep WebSidesway(ISection s, SteelGrade g, double unbracedLength, bool loadedFlangeRestrained, bool momentBelowYield, double? force = null)
    {
        Nbr8800.Positive(unbracedLength);
        var r = s.H / s.Tw / (unbracedLength / s.Bf);
        var limit = loadedFlangeRestrained ? 2.30 : 1.70;
        if (r > limit)
            return Info("nbr8800.local.flambagemlateral", $"Flambagem lateral da alma: não ocorre ((h/t_w)/(ℓ/b_f) = {r:0.##} > {limit:0.00})", "5.7.5.3");
        var cr = (momentBelowYield ? 32 : 16) * g.E;
        var bracket = loadedFlangeRestrained ? 0.94 + 0.37 * Math.Pow(r, 3) : 0.37 * Math.Pow(r, 3);
        var frd = cr * Math.Pow(s.Tw, 3) * s.Tf / (Nbr8800.GammaA1 * s.H * s.H) * bracket;
        return Step("nbr8800.local.flambagemlateral", "Flambagem lateral da alma",
            loadedFlangeRestrained ? "F_Rd = C_r·t_w³·t_f/(γ_a1·h²)·[0,94 + 0,37·((h/t_w)/(ℓ/b_f))³]" : "F_Rd = C_r·t_w³·t_f/(γ_a1·h²)·[0,37·((h/t_w)/(ℓ/b_f))³]",
            frd, loadedFlangeRestrained ? "5.7.5.2-a)" : "5.7.5.2-b)", force);
    }

    /// <summary>Instabilidade da alma por par de forças (5.7.6): F_Rd = 24·t_w³·√(E·f_y)/(γ_a1·h), metade a menos de d/2 da extremidade.</summary>
    public static CalcStep WebCompressionBuckling(ISection s, SteelGrade g, double endDistance, double? force = null)
    {
        var frd = 24 * Math.Pow(s.Tw, 3) * Math.Sqrt(g.E * g.Fy) / (Nbr8800.GammaA1 * s.H) * (endDistance < s.D / 2 ? 0.5 : 1.0);
        return Step("nbr8800.local.compressao", "Instabilidade da alma por compressão", "F_Rd = 24·t_w³·√(E·f_y)/(γ_a1·h)", frd, endDistance < s.D / 2 ? "5.7.6.3" : "5.7.6.2", force);
    }

    /// <summary>Cisalhamento do painel de alma do pilar (5.7.7.1): F_Rd = V_Rd, reduzida por (1,4 − N_Sd/N_pl) se N_Sd &gt; 0,4·N_pl, com A_w = d_c·t_w.</summary>
    public static CalcStep PanelZone(ISection column, SteelGrade g, double axialForce, double? panelShear = null)
    {
        var vrd = Nbr8800Flexure.Shear(column, g).Resistance;
        var npl = column.Area * g.Fy;
        var ratio = Math.Abs(axialForce) / npl;
        var frd = ratio <= 0.4 ? vrd : vrd * (1.4 - ratio);
        return Step("nbr8800.local.painel", "Cisalhamento do painel de alma do pilar", ratio <= 0.4 ? "F_Rd = V_Rd (A_w = d_c·t_w)" : "F_Rd = V_Rd·(1,4 − N_Sd/N_pl)", frd, "5.7.7.1", panelShear);
    }

    /// <summary>
    /// Enrijecedores para forças localizadas (5.7.9.4 e 5.7.9.5): barra comprimida com os enrijecedores e uma faixa de
    /// alma de 12·t_w (extremidade) ou 25·t_w (interno), comprimento 0,75·h, flambagem em relação ao plano médio da alma;
    /// largura + t_w/2 ≥ b_f/3 e espessura ≥ max(t_f/2; b_st/16).
    /// </summary>
    /// <param name="s">Perfil.</param>
    /// <param name="g">Aço.</param>
    /// <param name="width">Largura de um enrijecedor (um de cada lado).</param>
    /// <param name="thickness">Espessura.</param>
    /// <param name="atEnd">Enrijecedor de extremidade.</param>
    /// <param name="force">F_Sd (kN).</param>
    public static CalcStep Stiffener(ISection s, SteelGrade g, double width, double thickness, bool atEnd, double? force = null)
    {
        Nbr8800.Positive(width, thickness);
        var strip = (atEnd ? 12 : 25) * s.Tw;
        var area = 2 * width * thickness + strip * s.Tw;
        var inertia = thickness * Math.Pow(2 * width + s.Tw, 3) / 12 + strip * Math.Pow(s.Tw, 3) / 12;
        var ne = Euler(g.E, inertia, 0.75 * s.H);
        var chi = Chi(Math.Sqrt(area * g.Fy / ne));
        var nrd = chi * area * g.Fy / Nbr8800.GammaA1;
        var geometryOk = width + s.Tw / 2 >= s.Bf / 3 && thickness >= Math.Max(s.Tf / 2, width / 16);
        var step = Step("nbr8800.local.enrijecedor", "Enrijecedor para força localizada (barra comprimida)",
            "N_c,Rd = χ·A·f_y/γ_a1, A = 2·b_s·t_s + faixa de alma, L = 0,75·h", nrd, "5.7.9.4 e 5.7.9.5", force);
        if (!geometryOk)
        {
            step.Verdict = new TrailVerdict(false, double.PositiveInfinity);
            step.Comment = "Não atende 5.7.9.5: b_s + t_w/2 ≥ b_f/3 e t_s ≥ max(t_f/2; b_s/16).";
        }

        return step;
    }

    private static CalcStep Step(string id, string title, string formula, double frd, string item, double? force) => new()
    {
        Id = id,
        Title = title,
        Formula = formula,
        Value = frd,
        Unit = "kN",
        Norm = Nbr8800.Ref(item),
        Verdict = force is { } f ? Nbr8800.Verdict(f, frd) : null,
    };

    private static CalcStep Info(string id, string title, string item) => new()
    {
        Id = id,
        Title = title,
        Value = double.PositiveInfinity,
        Unit = "kN",
        Norm = Nbr8800.Ref(item),
        Verdict = new TrailVerdict(true, 0),
    };
}
