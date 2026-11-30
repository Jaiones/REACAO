using Reacao.Core.Model;

namespace Reacao.Core.Validation;

public enum IssueSeverity
{
    /// <summary>Impede o cálculo.</summary>
    Error,

    /// <summary>O cálculo roda, mas o resultado pode não ser o esperado.</summary>
    Warning,
}

/// <summary>Problema encontrado na verificação do modelo.</summary>
public sealed record ModelIssue(IssueSeverity Severity, string Code, string Message);

/// <summary>
/// Verificação do modelo antes do cálculo (galho "Modelo → Verificação do modelo" do mapa mental).
/// Mecanismos são detectados pelo solver, durante a fatoração da matriz de rigidez.
/// </summary>
public static class ModelValidator
{
    /// <summary>Tolerância geométrica para nós coincidentes e barras de comprimento nulo.</summary>
    public const double GeometricTolerance = 1e-9;

    public static IReadOnlyList<ModelIssue> Validate(StructuralModel model)
    {
        var issues = new List<ModelIssue>();

        if (model.Members.Count == 0)
        {
            issues.Add(new(IssueSeverity.Error, "MODELO_VAZIO", "O modelo não tem barras."));
        }

        if (model.Supports.Count == 0)
        {
            issues.Add(new(IssueSeverity.Error, "SEM_APOIOS", "O modelo não tem apoios."));
        }

        var nodes = model.Nodes.ToList();
        for (var i = 0; i < nodes.Count; i++)
        {
            for (var j = i + 1; j < nodes.Count; j++)
            {
                if (Math.Abs(nodes[i].X - nodes[j].X) < GeometricTolerance &&
                    Math.Abs(nodes[i].Y - nodes[j].Y) < GeometricTolerance)
                {
                    issues.Add(new(IssueSeverity.Error, "NOS_COINCIDENTES",
                        $"Os nós {nodes[i].Id} e {nodes[j].Id} estão na mesma posição."));
                }
            }
        }

        var connected = new HashSet<int>();
        var memberKeys = new HashSet<(int, int)>();
        foreach (var m in model.Members)
        {
            connected.Add(m.Start.Id);
            connected.Add(m.End.Id);

            if (m.Length < GeometricTolerance)
            {
                issues.Add(new(IssueSeverity.Error, "BARRA_COMPRIMENTO_NULO", $"A barra {m.Id} tem comprimento nulo."));
            }

            if (m.Section.Area <= 0 || m.Material.ElasticModulus <= 0)
            {
                issues.Add(new(IssueSeverity.Error, "PROPRIEDADE_INVALIDA",
                    $"A barra {m.Id} precisa de área e módulo de elasticidade positivos."));
            }

            if (m.Behavior == MemberBehavior.Frame && !(m.IsMomentFreeAtStart && m.IsMomentFreeAtEnd) && m.Section.Inertia <= 0)
            {
                issues.Add(new(IssueSeverity.Error, "PROPRIEDADE_INVALIDA",
                    $"A barra de pórtico {m.Id} precisa de momento de inércia positivo."));
            }

            var key = m.Start.Id < m.End.Id ? (m.Start.Id, m.End.Id) : (m.End.Id, m.Start.Id);
            if (!memberKeys.Add(key))
            {
                issues.Add(new(IssueSeverity.Warning, "BARRAS_SOBREPOSTAS",
                    $"Há mais de uma barra entre os nós {key.Item1} e {key.Item2}."));
            }
        }

        foreach (var n in nodes.Where(n => !connected.Contains(n.Id)))
        {
            issues.Add(new(IssueSeverity.Warning, "NO_SOLTO", $"O nó {n.Id} não está ligado a nenhuma barra."));
        }

        return issues;
    }
}
