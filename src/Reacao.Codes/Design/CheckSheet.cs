using System.Text;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>Fórmula em dois formatos: a notação própria da trilha e o LaTeX equivalente, para um renderizador de fórmulas.</summary>
public sealed record SheetFormula(string Text, string Tex)
{
    /// <summary>Fórmula a partir da notação da trilha.</summary>
    public static SheetFormula From(string text) => new(text, FormulaTex.From(text));
}

/// <summary>Linha do bloco "onde:": símbolo, significado, valor e unidade.</summary>
public sealed record SheetSymbol(string Symbol, string SymbolTex, string Meaning, double Value, string Unit);

/// <summary>Linha do quadro de flambagem (valor nulo = automático ou não se aplica).</summary>
public sealed record SheetBuckling(string Symbol, string Meaning, double? Value, string Unit);

/// <summary>Linha extra do cabeçalho (concreto: f_ck, aço, cobrimento, armadura adotada): número com unidade ou texto.</summary>
public sealed record SheetDetail(string Symbol, string Meaning, double? Value, string Unit, string? Text = null);

/// <summary>
/// Cabeçalho da ficha: barra, norma (por exemplo "ABNT NBR 8800:2024"; nula quando não houve verificação), seção,
/// material, propriedades e flambagem (unidades do núcleo, kN e m).
/// </summary>
public sealed record SheetHeader(
    int Member, string? Code, string Section, string Material, int StartNode, int EndNode, double Length,
    double Area, double InertiaY, double InertiaZ, double TorsionConstant, IReadOnlyList<SheetBuckling> Buckling)
{
    /// <summary>Linhas próprias do material (vazio no aço); o concreto põe aqui f_ck, aço, cobrimento e armadura adotada.</summary>
    public IReadOnlyList<SheetDetail> Details { get; init; } = [];
}

/// <summary>Subpasso de uma verificação, já pronto para mostrar.</summary>
public sealed record SheetStep(string Title, SheetFormula Formula, double Value, string Unit, NormReference? Norm, int Depth);

/// <summary>
/// Uma verificação na ficha, como o CYPE 3D apresenta: título com o item da norma, situação, critério com o resultado,
/// combinação e posição que governam, o bloco "onde:" com cada grandeza e os subpassos.
/// </summary>
public sealed record SheetItem(
    string Id, string Title, NormReference Reference, CheckStatus Status, double Utilization, string Combination, double X,
    SheetFormula Criterion, IReadOnlyList<SheetSymbol> Where, IReadOnlyList<SheetStep> Steps, string? Comment);

/// <summary>
/// Ficha de verificação de uma barra para a tela e para o relatório (ADR 0019): os dados da trilha arrumados para
/// mostrar, sem conta nova. Os números vêm em <c>double</c> e quem mostra formata na cultura do usuário.
/// </summary>
public sealed record CheckSheet(SheetHeader Header, CheckStatus Status, IReadOnlyList<SheetItem> Items, IReadOnlyList<CriteriaIssue> Notes)
{
    /// <summary>
    /// Ficha da barra <paramref name="result"/> a partir do modelo do documento (a barra inteira, não os trechos do
    /// cálculo).
    /// </summary>
    public static CheckSheet Build(StructuralModel model, MemberCheckResult result)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(result);
        var m = model.GetMember(result.MemberId);
        var d = model.EffectiveDesign(m);
        var lb = d.LateralBuckling;
        var length = DesignPiece.Of(model, m, out _)?.Length ?? m.Length;
        double? Lb(FlangeBracing? f) => f?.Segments(length).Max() ?? length;
        var header = new SheetHeader(
            m.Id, result.Checks.FirstOrDefault()?.Reference is { } r ? $"{r.Code}:{r.Edition}" : null, m.Section.Name, m.Material.Name, m.Start.Id, m.End.Id, m.Length,
            m.Section.Area, m.Section.InertiaY, m.Section.InertiaZ, m.Section.TorsionConstant,
            [
                new("K_yL_y", "comprimento de flambagem em torno de y local", (d.BucklingY ?? new BucklingAxis()).EffectiveLength(length), "m"),
                new("K_zL_z", "comprimento de flambagem em torno de z local", (d.BucklingZ ?? new BucklingAxis()).EffectiveLength(length), "m"),
                new("L_b,sup", "maior trecho destravado da mesa superior", Lb(lb?.Top), "m"),
                new("L_b,inf", "maior trecho destravado da mesa inferior", Lb(lb?.Bottom), "m"),
                new("C_b", "fator de modificação do momento (nulo = calculado pelo diagrama)", lb?.Cb, ""),
            ]);
        var items = result.Checks.Select(Item).ToList();
        return new CheckSheet(header, result.Status, items, result.Notes);
    }

    private static SheetItem Item(MemberCheck c)
    {
        var t = c.Trail;
        var where = Demand(c.Forces).ToList();
        foreach (var s in t.All().SelectMany(x => x.Symbols))
        {
            if (where.All(w => w.Symbol != s.Name))
                where.Add(new SheetSymbol(s.Name, FormulaTex.From(s.Name), s.Meaning, s.Value, s.Unit));
        }

        var steps = new List<SheetStep>();
        void Walk(CalcStep s, int depth)
        {
            foreach (var sub in s.Steps)
            {
                steps.Add(new SheetStep(sub.Title, SheetFormula.From(sub.Formula), sub.Value, sub.Unit, sub.Norm, depth));
                Walk(sub, depth + 1);
            }
        }

        Walk(t, 0);
        var status = c.Ok ? CheckStatus.Ok : CheckStatus.Fails;
        return new SheetItem(c.Id, c.Title, c.Reference, status, c.Utilization, c.Combination, c.X,
            SheetFormula.From(t.Formula), where, steps, t.Comment);
    }

    /// <summary>
    /// Esforços da seção que governa, os não nulos, nos eixos locais da barra e com a convenção do núcleo (N positivo =
    /// tração). O índice "loc" os separa dos símbolos da norma (M_x,Sd, M_y,Sd), que vêm da trilha nos eixos do perfil.
    /// </summary>
    private static IEnumerable<SheetSymbol> Demand(SectionForces? f)
    {
        if (f is null)
            yield break;
        (string Name, double Value, string Unit, string Meaning)[] all =
        [
            ("N_loc", f.N, "kN", "força axial solicitante na barra (positiva de tração)"),
            ("V_y,loc", f.Vy, "kN", "força cortante solicitante na direção y local da barra"),
            ("V_z,loc", f.Vz, "kN", "força cortante solicitante na direção z local da barra"),
            ("T_loc", f.T, "kN·m", "momento de torção solicitante na barra"),
            ("M_y,loc", f.My, "kN·m", "momento fletor solicitante em torno do eixo y local da barra (não é o M_y,Sd da norma)"),
            ("M_z,loc", f.Mz, "kN·m", "momento fletor solicitante em torno do eixo z local da barra"),
        ];
        foreach (var (name, value, unit, meaning) in all)
        {
            if (Math.Abs(value) > 1e-9)
                yield return new SheetSymbol(name, FormulaTex.From(name), meaning, value, unit);
        }
    }
}

/// <summary>
/// Passa a notação das trilhas para LaTeX: índices (<c>N_c,Rd</c> → <c>N_{\mathrm{c,Rd}}</c>), letras gregas,
/// operadores (·, ≤, ≥, ×, √(...), ², ³) e min/max. A notação própria continua sendo a fonte; o LaTeX é só para mostrar.
/// </summary>
public static class FormulaTex
{
    private static readonly Dictionary<char, string> Symbols = new()
    {
        ['α'] = @"\alpha", ['β'] = @"\beta", ['γ'] = @"\gamma", ['δ'] = @"\delta", ['ε'] = @"\varepsilon", ['ζ'] = @"\zeta",
        ['η'] = @"\eta", ['θ'] = @"\theta", ['κ'] = @"\kappa", ['λ'] = @"\lambda", ['μ'] = @"\mu", ['ν'] = @"\nu", ['ξ'] = @"\xi",
        ['π'] = @"\pi", ['ρ'] = @"\rho", ['σ'] = @"\sigma", ['τ'] = @"\tau", ['φ'] = @"\phi", ['χ'] = @"\chi", ['ψ'] = @"\psi",
        ['ω'] = @"\omega", ['Δ'] = @"\Delta", ['Σ'] = @"\Sigma", ['Φ'] = @"\Phi", ['Ω'] = @"\Omega",
        ['·'] = @"\cdot", ['≤'] = @"\le", ['≥'] = @"\ge", ['×'] = @"\times", ['≠'] = @"\ne", ['≈'] = @"\approx", ['−'] = "-",
        ['ℓ'] = @"\ell", ['→'] = @"\to",
    };

    /// <summary>LaTeX da fórmula (sem os delimitadores <c>$</c>).</summary>
    public static string From(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        var o = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '_' && i + 1 < text.Length)
            {
                // Índice: letras, números, vírgula e ponto até um espaço ou operador.
                var j = i + 1;
                while (j < text.Length && (char.IsLetterOrDigit(text[j]) || text[j] is ',' or '.' or '\'') && !(text[j] == ',' && j + 1 < text.Length && text[j + 1] == ' '))
                    j++;
                o.Append("_{").Append(Sub(text[(i + 1)..j])).Append('}');
                i = j - 1;
            }
            else if (ch == '√' && i + 1 < text.Length && text[i + 1] == '(' && Close(text, i + 1) is var close and > 0)
            {
                o.Append(@"\sqrt{").Append(From(text[(i + 2)..close])).Append('}');
                i = close;
            }
            else if (ch is '²' or '³' or '⁴')
            {
                o.Append("^{").Append(ch switch { '²' => '2', '³' => '3', _ => '4' }).Append('}');
            }
            else if (Symbols.TryGetValue(ch, out var tex))
            {
                o.Append(tex).Append(i + 1 < text.Length && char.IsLetter(text[i + 1]) ? " " : string.Empty);
            }
            else if ((text.AsSpan(i).StartsWith("min(") || text.AsSpan(i).StartsWith("max(")) && (i == 0 || !char.IsLetter(text[i - 1])))
            {
                o.Append('\\').Append(text, i, 3);
                i += 2;
            }
            else if (ch is '{' or '}' or '%' or '#' or '&')
            {
                o.Append('\\').Append(ch);
            }
            else
            {
                o.Append(ch);
            }
        }

        return o.ToString();
    }

    private static string Sub(string s) =>
        s.Length == 1 || s.All(char.IsDigit) ? s : $@"\mathrm{{{string.Concat(s.Select(c => Symbols.TryGetValue(c, out var t) ? t + " " : c.ToString()))}}}";

    private static int Close(string text, int open)
    {
        var depth = 0;
        for (var k = open; k < text.Length; k++)
        {
            if (text[k] == '(')
                depth++;
            else if (text[k] == ')' && --depth == 0)
                return k;
        }

        return -1;
    }
}
