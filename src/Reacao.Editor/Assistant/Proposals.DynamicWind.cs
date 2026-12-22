using System.Runtime.CompilerServices;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Caso de vento dinâmico (NBR 6123:2023, 9.4, método discreto) pelo mesmo cálculo da tela Carregamentos > Vento
/// dinâmico (<see cref="DynamicWindRun"/>): modal com as massas da configuração (ou dos casos permanentes), modo de maior
/// massa na direção do vento, V0, S1, S3 e categoria do vento do projeto. ζ sai da Tabela 31 pelo tipo de edificação;
/// Ca é do usuário. Grava como a tela: caso de mesmo nome troca as cargas.
/// </summary>
/// <param name="Edificacao">Tipo de edificação da Tabela 31 (id, por exemplo concreto-aporticado ou edificio-aco-soldado).</param>
/// <param name="Ca">Coeficiente de arrasto da edificação, informado pelo usuário.</param>
/// <param name="Direcao">Direção do vento em graus: 0, 90, 180 ou 270.</param>
/// <param name="Largura">Largura da face ao vento (m); sem ela, a da projeção do modelo.</param>
public sealed record DynamicWindOp(string Edificacao, double Ca, double Direcao = 0, double? Largura = null) : ProposalOperation
{
    private static readonly ConditionalWeakTable<ModelDocument, Dictionary<DynamicWindOp, DynamicWindRunResult>> Cache = new();

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var r = Run(d);
        var w = r.Wind;
        var name = w.Case.Name;
        var exists = d.LoadCases.Any(c => c.Name == name);
        var changes = new List<ProposalChange>
        {
            new($"caso {name}", exists ? "existe: as cargas serão trocadas" : "não existe",
                $"{w.Case.NodalLoads.Count} forças nodais, total {F(w.Levels.Sum(l => l.Mean + l.Fluctuating))} kN na direção {F(Direcao)}°"),
            new("modo usado", "—", $"{r.Mode}º modo, f = {F(r.Frequency)} Hz, massa mobilizada {F(r.MassRatio * 100)} %"),
            new("ξ e q0", "—", $"ξ = {F(w.Xi)}, q0 = {F(w.ReferencePressure)} kN/m²"),
        };
        changes.AddRange(w.Levels.Select(l => new ProposalChange($"cota {F(l.Z)} m", "—",
            $"média {F(l.Mean)} kN + flutuante {F(l.Fluctuating)} kN = {F(l.Mean + l.Fluctuating)} kN")));
        changes.AddRange(w.Warnings.Select(x => new ProposalChange("aviso", "—", x)));
        changes.Add(new ProposalChange("não incluído", "—",
            "só este modo (sem o 2º modo nem a combinação da 9.4.4) e sem a resposta transversal; as combinações não mudam: inclua o caso nelas"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d) => SeismicEdits.PutForceCases([Run(d).Wind.Case], "edit.dynamicWindCase");

    private DynamicWindRunResult Run(ModelDocument d)
    {
        var byDoc = Cache.GetOrCreateValue(d);
        lock (byDoc)
        {
            if (byDoc.TryGetValue(this, out var cached))
                return cached;
            var w = d.Wind ?? throw new ProposalException("O projeto não tem dados de vento (V0, S1, S3, categoria): proponha gerar_vento ou preencha Carregamentos > Vento antes.");
            var codes = new DynamicWind(Nbr6123.Edition2023);
            var type = codes.BuildingTypes.FirstOrDefault(t => string.Equals(t.Id, Edificacao?.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ProposalException($"Tipo de edificação \"{Edificacao}\" não está na Tabela 31. Use um de: {string.Join(", ", codes.BuildingTypes.Select(t => $"{t.Id} ({t.Description})"))}.");
            if (Ca <= 0 || !double.IsFinite(Ca))
                throw new ProposalException("Ca precisa ser positivo: peça ao usuário o coeficiente de arrasto da edificação.");
            if (Direcao is not (0 or 90 or 180 or 270))
                throw new ProposalException("Direção do vento dinâmico: 0, 90, 180 ou 270 graus.");
            if (Largura is { } b && (b <= 0 || !double.IsFinite(b)))
                throw new ProposalException("Largura precisa ser positiva.");
            if (!Enum.TryParse<TerrainCategory>(w.Category, true, out var category))
                throw new ProposalException($"Categoria de terreno \"{w.Category}\" desconhecida no vento do projeto.");
            try
            {
                return byDoc[this] = DynamicWindRun.Run(d, Direcao, w.V0, w.S1, Nbr6123.Edition2023.S3(w.S3Group).Value, category, type.Zeta, Ca, Largura);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                // Fora das Figuras 20 a 24 a norma não dá ξ; a mensagem da Codes já explica.
                throw new ProposalException("Vento dinâmico: " + e.Message);
            }
        }
    }
}
