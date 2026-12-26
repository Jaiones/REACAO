using Reacao.Codes.Design;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// "De onde veio este momento?": os esforços da barra numa combinação e seção, como a aba de verificações os lê, e a
    /// parcela de cada caso (fator da combinação × esforço do caso, ambos do solver). Sem combinação e seção, usa as da
    /// verificação que governa a barra. Em 1ª ordem linear a soma das parcelas é o total; com P-Delta, tirante desligado
    /// ou redução de sobrecarga, a diferença é dita e só o total é o do cálculo.
    /// </summary>
    public static ForceOriginReport ForceOrigin(ModelDocument document, string source, int barra, string? combinacao = null, double? x = null)
    {
        using var profileScope = Catalog.ProfileScope.For(document);
        var result = Analyze(document);
        if (result.Model is null)
            throw new ProposalException("O modelo não foi calculado: veja as mensagens em reacao_resultados.");
        var model = ModelBridge.ToModel(document);
        var member = model.Members.FirstOrDefault(m => m.Id == barra) ?? throw new ProposalException($"A barra {barra} não existe no modelo.");
        var forces = new ResultDesignForces(result);
        CheckInfo? governing = null;
        if (combinacao is null || x is null)
        {
            if (!forces.Combinations.Any(c => c.Ultimate))
                throw new ProposalException(NoUltimate(document, result));
            var r = Design(model, forces, [barra]).Results.Single();
            if (r.Governing is not { } g)
                throw new ProposalException($"A barra {barra} não tem verificação que governa: diga a combinação e a posição (x em m do nó inicial).");
            governing = Check(g, trail: false);
            combinacao ??= g.Combination;
            x ??= g.X;
        }

        var combination = model.Combinations.FirstOrDefault(c => string.Equals(c.Name, combinacao, StringComparison.OrdinalIgnoreCase))
            ?? throw new ProposalException($"Combinação \"{combinacao}\" não existe. As do modelo: {string.Join(", ", model.Combinations.Take(30).Select(c => c.Name))}{(model.Combinations.Count > 30 ? "..." : "")}.");
        var length = member.Length;
        if (x < -1e-9 || x > length + 1e-9)
            throw new ProposalException($"A posição {x} m está fora da barra {barra}, que tem {length:0.###} m.");
        var total = forces.ForcesAt(barra, combination.Name, x.Value)
            ?? throw new ProposalException($"A combinação \"{combination.Name}\" não tem resultado: veja as mensagens do cálculo.");
        var parts = combination.Terms.Select(t => (t.Case, t.Factor, Forces: forces.CaseForcesAt(barra, t.Case.Name, x.Value))).ToList();
        var shares = parts.Select(p => new ForceShare(p.Case.Name, p.Case.Nature.ToString(), p.Factor,
            p.Forces is { } f ? Scale(f, p.Factor) : null)).ToList();
        var sum = new double[6];
        foreach (var s in shares.Where(s => s.Parcela is not null))
            for (var i = 0; i < 6; i++)
                sum[i] += s.Parcela![i];
        var totalArray = Values(total);
        var scale = Math.Max(1e-6, totalArray.Max(Math.Abs));
        var off = Enumerable.Range(0, 6).Max(i => Math.Abs(sum[i] - totalArray[i])) > 0.01 * scale;
        var note = off
            ? "A soma das parcelas difere do total: a combinação tem efeito que não se soma caso a caso (P-Delta, tirante desligado na compressão ou redução de sobrecarga). Só o total é o do cálculo; as parcelas mostram de onde vem a maior parte."
            : result.SecondOrder is true ? "A soma das parcelas é o total com diferença de até 1%: os efeitos de 2ª ordem (P-Delta) são pequenos nesta barra."
            : "A soma das parcelas é o total (cálculo linear, 1ª ordem).";
        return new ForceOriginReport(source, barra, member.Section.Name, combination.Name, combination.Description, x.Value, totalArray, shares, sum, note, governing);
    }

    private static double[] Values(SectionForces f) => [f.N, f.Vy, f.Vz, f.T, f.My, f.Mz];

    private static double[] Scale(SectionForces f, double factor) => Values(f).Select(v => v * factor).ToArray();
}

/// <summary>
/// Origem dos esforços de uma barra. Os vetores são N, Vy, Vz (kN), T, My, Mz (kN·m), nos eixos locais, como a aba de
/// verificações. <c>Governa</c> vem preenchido quando a combinação e a seção saíram da verificação que governa.
/// </summary>
public sealed record ForceOriginReport(string Arquivo, int Barra, string Secao, string Combinacao, string? Expressao, double X,
    IReadOnlyList<double> Total, IReadOnlyList<ForceShare> Parcelas, IReadOnlyList<double> SomaDasParcelas, string Nota, CheckInfo? Governa);

/// <summary>Parcela de um caso: fator da combinação e fator × esforço do caso (N, Vy, Vz, T, My, Mz); nula sem resultado do caso.</summary>
public sealed record ForceShare(string Caso, string Natureza, double Fator, IReadOnlyList<double>? Parcela);
