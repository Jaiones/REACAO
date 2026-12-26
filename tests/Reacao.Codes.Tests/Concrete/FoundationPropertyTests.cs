using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Propriedades das sapatas e blocos com casos sorteados: consequências físicas, sem tabela de referência. O número que
/// abre cada linha do erro é a semente que repete o caso.
/// </summary>
public class FoundationPropertyTests
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 2000;

    private sealed record Case(FootingData Footing, PileCapData Cap, FoundationLoad[] Loads, bool IsFooting)
    {
        public static Case Random(int seed)
        {
            var r = new Random(seed);
            double Between(double a, double b) => a + (b - a) * r.NextDouble();
            double Around(double x) => r.Next(4) == 0 ? 0 : Between(-x, x);
            var (ap, bp, h) = (Between(0.2, 0.6), Between(0.2, 0.6), Between(0.3, 0.9));
            var (a, b) = (ap + Between(0.3, 3 * h), bp + Between(0.3, 3 * h));
            var footing = new FootingData(a, b, h, ap, bp, 0.05, 25, Between(100, 400)) { SoilFriction = r.Next(2) == 0 ? 0.5 : null };
            var piles = r.Next(2, 9);
            var cap = new PileCapData(piles, Between(0.5, 1.0) / Math.Sin(Math.PI / piles) / 1.5, Between(0, Math.PI), Between(0.6, 1.4), ap, bp, 0.3, 400, 0.05, 25) { Weight = Between(0, 60) };
            var scale = a * b * footing.AllowableSoilPressure;
            FoundationLoad Next(bool ultimate, int i) => new($"{(ultimate ? "ELU" : "ELS")}{i}", ultimate, r.Next(8) == 0 ? -Between(0, footing.Weight) : Between(0.05, 1.2) * scale,
                Around(0.15 * scale * a), Around(0.15 * scale * b), Around(0.1 * scale), Around(0.1 * scale));
            return new(footing, cap, [Next(true, 0), Next(true, 1), Next(false, 0), Next(false, 1)], r.Next(2) == 0);
        }

        public MemberCheckResult Check(params FoundationLoad[] loads) => IsFooting ? FoundationDesigner.Footing(1, Footing, loads) : FoundationDesigner.PileCapCheck(1, Cap, loads);
    }

    private static void Each(Func<Case, string?> property)
    {
        var errors = Enumerable.Range(1, Seeds).AsParallel().AsOrdered().Select(seed =>
        {
            var c = Case.Random(seed);
            return property(c) is { } e ? $"{seed} {(c.IsFooting ? c.Footing : c.Cap)}: {e}" : null;
        }).OfType<string>().ToList();
        Assert.True(errors.Count == 0, $"{errors.Count} de {Seeds} casos:\n{string.Join("\n", errors.Take(10))}");
    }

    private static double Value(MemberCheckResult r, string id) => r.Checks.Where(c => c.Id == id).Select(c => c.Utilization).DefaultIfEmpty(0).Max();

    private static string? Worse(MemberCheckResult light, MemberCheckResult heavy, Func<string, bool>? which = null)
    {
        if (heavy.Status == CheckStatus.Ok && light.Status != CheckStatus.Ok && which is null)
            return $"{light.Status} vira Ok";
        // A combinação que levanta ou tomba a sapata reprova ali e sai das outras verificações.
        return light.Checks.Where(c => which?.Invoke(c.Id) ?? true).FirstOrDefault(c => Value(heavy, c.Id) < c.Utilization * (1 - 1e-6) - 1e-9 && !heavy.Checks.Any(k => double.IsPositiveInfinity(k.Utilization) || k.Id is "TOMBAMENTO" or "ARRANCAMENTO" && !k.Ok)) is { } c
            ? $"{c.Id} cai de {c.Utilization:0.0000} para {Value(heavy, c.Id):0.0000}" : null;
    }

    /// <summary>O aumento da compressão pode ajudar (tombamento, contato, deslizamento): só momento e força horizontal crescem.</summary>
    [Fact]
    public void Aumentar_momento_e_forca_horizontal_nao_melhora() => Each(c =>
        Worse(c.Check(c.Loads), c.Check([.. c.Loads.Select(l => l with { Ma = 1.3 * l.Ma, Mb = 1.3 * l.Mb, Ha = 1.3 * l.Ha, Hb = 1.3 * l.Hb })])));

    [Fact]
    public void Aumentar_a_forca_centrada_nao_melhora() => Each(c =>
    {
        FoundationLoad[] Centered(double k) => [.. c.Loads.Select(l => l with { N = k * Math.Abs(l.N), Ma = 0, Mb = 0, Ha = 0, Hb = 0 })];
        return Worse(c.Check(Centered(1)), c.Check(Centered(1.3)));
    });

    [Fact]
    public void Varias_combinacoes_dao_a_pior_de_cada_uma() => Each(c =>
        c.Loads.Where(l => l.Ultimate).SelectMany(u => c.Loads.Where(l => !l.Ultimate).Select(s => Worse(c.Check(u, s), c.Check(c.Loads)))).FirstOrDefault(e => e is not null));

    [Fact]
    public void Trocar_o_sinal_dos_esforcos_ou_as_direcoes_nao_muda_a_sapata() => Each(c =>
    {
        if (!c.IsFooting)
            return null;
        var f = c.Footing;
        var a = c.Check(c.Loads);
        foreach (var other in new[]
        {
            c.Check([.. c.Loads.Select(l => l with { Ma = -l.Ma, Ha = -l.Ha })]),
            FoundationDesigner.Footing(1, f with { A = f.B, B = f.A, Ap = f.Bp, Bp = f.Ap }, [.. c.Loads.Select(l => l with { Ma = l.Mb, Mb = l.Ma, Ha = l.Hb, Hb = l.Ha })]),
        })
        {
            if (a.Status != other.Status || a.Checks.Any(k => k.Utilization < 1e6 && Math.Abs(k.Utilization - Value(other, k.Id)) > 1e-5 * Math.Max(1, k.Utilization)))
                return $"{string.Join(" ", a.Checks.Select(k => $"{k.Id} {k.Utilization:0.0000}/{Value(other, k.Id):0.0000}"))}";
        }

        return null;
    });

    /// <summary>As bielas ficam de fora: a sapata menor com a mesma altura tem bielas mais íngremes.</summary>
    [Fact]
    public void Reduzir_a_base_nao_melhora_solo_nem_equilibrio() => Each(c =>
    {
        var f = c.Footing;
        var smaller = f with { A = Math.Max(0.9 * f.A, f.Ap + 0.01) };
        return Worse(FoundationDesigner.Footing(1, f, c.Loads), FoundationDesigner.Footing(1, smaller with { Weight = FoundationDesigner.ConcreteUnitWeight * smaller.A * f.B * f.H }, c.Loads),
            // A aba mais curta tem menos peso em balanço: a face de cima melhora com a base menor.
            id => !id.StartsWith("BIELA", StringComparison.Ordinal) && id != "FLEXAO_FACE_SUPERIOR");
    });
}
