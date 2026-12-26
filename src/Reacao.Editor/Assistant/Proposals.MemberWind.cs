using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Vento direto nas barras (NBR 6123, Seção 8) pelo mesmo cálculo da tela de cálculos do vento (aba Barras):
/// <see cref="MemberWindLoads"/> com a pressão do vento do projeto, um caso por direção, gravados por
/// <see cref="WindEdits.AddMemberCases"/> no grupo alternativo "Vento nas barras". Caso de mesmo nome é refeito.
/// </summary>
/// <param name="Barras">Barras que recebem o vento.</param>
/// <param name="Arranjo">trelicas (reticulados planos paralelos), torre_quadrada, torre_triangular ou isoladas (Tabela 26 pela forma do perfil).</param>
/// <param name="Direcoes">Direções em graus (0 = vento ao longo de +X); sem elas, 0 e 90.</param>
/// <param name="Acrescimo">Só nas isoladas: largura (m) somada à da seção, para o que ela não tem (cordão de luzes, cabos, revestimento).</param>
/// <param name="BarrasAcrescimo">Barras que levam o acréscimo; sem elas, todas.</param>
public sealed record MemberWindOp(IReadOnlyList<int> Barras, string Arranjo = "trelicas", IReadOnlyList<double>? Direcoes = null,
    double Acrescimo = 0, IReadOnlyList<int>? BarrasAcrescimo = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var changes = new List<ProposalChange>();
        foreach (var m in Run(d))
        {
            var exists = d.LoadCases.Any(c => c.Name == m.Case.Name && c.WindOrigin is null);
            changes.Add(new ProposalChange($"caso {m.Case.Name}", exists ? "existe: as cargas serão refeitas" : "não existe",
                $"{m.Case.UniformLoads.Count + m.Case.DistributedLoads.Count} cargas nas barras, área de sombra {F(m.ShadowArea)} m²"));
            changes.AddRange(m.Warnings.Select(w => new ProposalChange("aviso", "—", w)));
        }

        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d) => WindEdits.AddMemberCases(Run(d).Select(m => m.Case).ToList());

    private List<MemberWindCase> Run(ModelDocument d)
    {
        if (Barras is null || Barras.Count == 0)
            throw new ProposalException("Informe as barras que recebem o vento.");
        var w = d.Wind is { V0: > 0 } x ? x
            : throw new ProposalException("O projeto não tem vento definido (V0): proponha gerar_vento ou preencha Carregamentos > Vento antes.");
        var missing = Barras.Where(id => !d.Members.ContainsKey(id)).ToList();
        if (missing.Count > 0)
            throw new ProposalException($"Barras inexistentes: {string.Join(", ", missing)}.");
        var kind = (Arranjo ?? "trelicas").Trim().ToLowerInvariant();
        if (kind is not ("trelicas" or "torre_quadrada" or "torre_triangular" or "isoladas"))
            throw new ProposalException($"Arranjo \"{Arranjo}\": use trelicas, torre_quadrada, torre_triangular ou isoladas.");
        var directions = Direcoes is { Count: > 0 } dirs ? dirs : [0, 90];
        if (directions.Any(a => !double.IsFinite(a)))
            throw new ProposalException("Direção inválida.");

        if (!(Acrescimo >= 0 && Acrescimo < 1))
            throw new ProposalException("Acréscimo de largura entre 0 e 1 m (é a largura do que a seção não tem, em m).");
        if (Acrescimo > 0 && kind != "isoladas")
            throw new ProposalException("O acréscimo de largura só vale no arranjo isoladas (Tabela 26 barra a barra).");
        if (BarrasAcrescimo?.FirstOrDefault(id => !Barras.Contains(id)) is { } outside and not 0)
            throw new ProposalException($"A barra {outside} do acréscimo não está nas barras do vento.");
        var extra = Acrescimo > 0 ? (BarrasAcrescimo ?? Barras).Distinct().ToDictionary(id => id, _ => Acrescimo) : null;

        var ids = Barras.ToHashSet();
        var members = ModelBridge.ToModel(d).Members.Where(m => ids.Contains(m.Id)).ToList();
        var points = members.SelectMany(m => new[] { m.StartPoint, m.EndPoint }).ToList();
        var largest = new[] { points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y), points.Max(p => p.Z) - points.Min(p => p.Z) }.Max();
        var code = w.Edition == "NBR6123:1988" ? Nbr6123.Edition1988 : Nbr6123.Edition2023;
        if (!Enum.TryParse<TerrainCategory>(w.Category, true, out var category))
            throw new ProposalException($"Categoria de terreno \"{w.Category}\" desconhecida no vento do projeto.");
        var cls = w.BuildingClass is null ? code.ClassFor(largest) : Enum.Parse<BuildingClass>(w.BuildingClass);
        try
        {
            var q = MemberWindLoads.Pressure(code, w.V0, w.S1, category, cls, w.S3Group);
            return directions.Select(a =>
            {
                var name = $"Vento nas barras {F(a)}°";
                return kind switch
                {
                    "torre_quadrada" => MemberWindLoads.Tower(name, members, code, TowerSection.Square, q, a),
                    "torre_triangular" => MemberWindLoads.Tower(name, members, code, TowerSection.Triangle, q, a),
                    "isoladas" => MemberWindLoads.IsolatedBars(name, members, code, q, a, extraWidth: extra),
                    _ => MemberWindLoads.PlaneLattices(name, members, code, q, a),
                };
            }).ToList();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            throw new ProposalException("Vento nas barras: " + e.Message);
        }
    }
}
