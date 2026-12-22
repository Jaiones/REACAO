using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Sapata redimensionada: a gravada, a proposta e a verificação da proposta (Ok se nada falha).</summary>
public sealed record FootingResize(Foundation Before, Foundation After, MemberCheckResult Check)
{
    public bool Ok => Check.Status != CheckStatus.Fails && Check.Status != CheckStatus.NotChecked;

    public bool Changed => Before != After;
}

public static partial class FoundationDesigner
{
    /// <summary>
    /// Propõe dimensões para a sapata isolada que não atende (a flexível primeiro sobe h até ficar rígida): cresce a e b de <paramref name="step"/> em
    /// <paramref name="step"/> com balanços iguais (a − ap = b − bp, a prática que iguala as armaduras nas duas
    /// direções) e h subindo de 5 em 5 cm até ficar rígida (h ≥ (a − ap)/3, 22.6.1), até todas as verificações
    /// atenderem. As barras gravadas mantêm φ e espaçamento, com a quantidade refeita para a nova largura. Não grava
    /// nada; sapata que já atende volta igual. Sem solução até <paramref name="maxSide"/>, devolve a última tentativa
    /// com <see cref="FootingResize.Ok"/> falso (pede bloco sobre estacas ou outra solução).
    /// </summary>
    public static FootingResize Resize(Foundation f, Func<int, IReadOnlyList<FoundationLoad>> loadsAt, Func<int, (double X, double Y)> nodeXY,
        double step = 0.05, double maxSide = 6)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f.Kind != FoundationKind.Footing || f.Columns.Count != 1 || !(step > 0))
            throw new ArgumentException("Redimensiona só sapata isolada de um pilar, com passo maior que zero.");
        var column = f.Columns[0];
        // Sapata flexível sobe h primeiro: sem isso nem chega a ser verificada pelo modelo de bielas.
        var current = f with { H = Rigid(f.A, f.B, f.H) };
        var check = Check(current, loadsAt, nodeXY);
        while (check.Status == CheckStatus.Fails && current.A + step <= maxSide + 1e-9)
        {
            // Balanço comum: o maior dos dois, mais um passo.
            var overhang = Math.Max(current.A - column.Ap, current.B - column.Bp) + step;
            var (a, b) = (Math.Round(column.Ap + overhang, 6), Math.Round(column.Bp + overhang, 6));
            current = current with { A = a, B = b, H = Rigid(a, b, current.H), Bars = Rebar(current, a, b) };
            check = Check(current, loadsAt, nodeXY);
        }

        return new FootingResize(f, current, check);

        double Rigid(double a, double b, double h)
        {
            while (!SpreadFooting.IsRigid(a, b, column.Ap, column.Bp, h))
                h = Math.Round(h + 0.05, 6);
            return h;
        }
    }

    // Mesmo φ e espaçamento das barras gravadas na nova largura: "a" se distribui ao longo de b e "b" ao longo de a.
    private static IReadOnlyList<FoundationBars>? Rebar(Foundation f, double a, double b) => f.Bars?.Select(bar =>
    {
        var (oldWidth, width) = bar.Position == "a" ? (f.B, b) : (f.A, a);
        var spacing = bar.Spacing ?? (bar.Count > 1 ? (oldWidth - 2 * f.Cover) / (bar.Count - 1) : oldWidth);
        return bar with { Count = Math.Max(bar.Count, (int)Math.Floor((width - 2 * f.Cover) / spacing + 1e-9) + 1) };
    }).ToList();
}
