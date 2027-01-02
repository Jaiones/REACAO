using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Guarda-corpo de varanda, escada ou mezanino na viga de borda (NBR 6120:2019, 6.3, Tabela 12): força horizontal para fora e a
/// torção do braço de 1,1 m.
/// </summary>
/// <param name="Barras">Vigas de borda onde o guarda-corpo se apoia.</param>
/// <param name="Local">Linha da Tabela 12 (areas-privativas, escadas-privativas, acesso-publico, ...); sem ela, use <paramref name="Forca"/>.</param>
/// <param name="Forca">Força horizontal em kN/m, quando não vem de <paramref name="Local"/>.</param>
/// <param name="Altura">Altura da força acima do eixo da viga, m; padrão 1,1 m da norma.</param>
/// <param name="Caso">Caso de carga; criado como variável, se faltar.</param>
/// <param name="CargaVertical">Carga vertical na borda, kN/m para baixo: 2 em balcão, sacada, varanda e terraço (Tabela 10, nota); nula, sem carga vertical.</param>
public sealed record BarrierLoadOp(IReadOnlyList<int> Barras, string? Local = null, double? Forca = null, double? Altura = null, string Caso = "Guarda-corpo",
    double? CargaVertical = null)
    : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (force, height, source) = Check(d);
        var vertical = CargaVertical ?? 0;
        var loads = BarrierLoadEdits.Loads(d, Barras, force, height, vertical);
        List<ProposalChange> changes = [.. loads.OfType<MemberUniformLoad>().Where(l => l.Direction != LoadDirection.GlobalZ).GroupBy(l => l.Member.Id).Select(g => new ProposalChange($"caso {Case()}, barra {g.Key}", "—",
            $"{F(force)} kN/m para fora a {F(height)} m ({source}) e torção de {F(force * height)} kN·m/m" + (vertical > 0 ? $"; {F(vertical)} kN/m para baixo na borda" : "")))];
        if (CargaVertical is null)
            changes.Add(new ProposalChange("aviso", "—", "sem carga vertical na borda: em balcão, sacada, varanda ou terraço a NBR 6120:2019 (Tabela 10) pede também 2 kN/m vertical onde há guarda-corpo; informe cargaVertical"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (force, height, _) = Check(d);
        return BarrierLoadEdits.Put([.. Barras.Distinct()], Case(), force, height, CargaVertical ?? 0);
    }

    private string Case() => string.IsNullOrWhiteSpace(Caso) ? "Guarda-corpo" : Caso.Trim();

    private (double Force, double Height, string Source) Check(ModelDocument d)
    {
        if (Barras is not { Count: > 0 })
            throw new ProposalException("Informe as vigas de borda do guarda-corpo.");
        if (Barras.Where(id => !d.Members.ContainsKey(id)).ToList() is { Count: > 0 } missing)
            throw new ProposalException($"Barras que não existem: {string.Join(", ", missing)}.");
        var rules = Nbr6120.Edition2019.Rules;
        var height = Altura ?? rules.BarrierForceHeight;
        if (!double.IsFinite(height) || height < 0 || height > 3)
            throw new ProposalException("Altura da força entre 0 e 3 m acima do eixo da viga.");
        if (CargaVertical is { } v && (!double.IsFinite(v) || v < 0 || v > 20))
            throw new ProposalException("Carga vertical na borda em kN/m, entre 0 e 20.");
        if (Local is { Length: > 0 } id)
        {
            var row = rules.BarrierForces.FirstOrDefault(b => b.Id == id)
                ?? throw new ProposalException($"Linha da Tabela 12 desconhecida: {id}. Use uma de: {string.Join(", ", rules.BarrierForces.Select(b => b.Id))}.");
            return (row.Force, height, $"NBR 6120:2019, Tabela 12, {row.Location}");
        }

        if (Forca is not { } f || !double.IsFinite(f) || f <= 0 || f > 10)
            throw new ProposalException("Informe a linha da Tabela 12 (Local) ou a força em kN/m, entre 0 e 10.");
        return (f, height, "força informada");
    }
}
