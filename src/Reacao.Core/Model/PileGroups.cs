namespace Reacao.Core.Model;

/// <summary>
/// Estacas que trabalham em grupo (formato 44, ADR 0268): os nós são apoios com a mola vertical de uma estaca isolada, e
/// cada estaca carregada afunda as vizinhas. O recalque da estaca i é w_i = (N_i + Σ ξ·ψ(s_ij)·N_j) / k, com
/// ψ(s) = ln(r_m/s) / ln(r_m/r_0) até o raio de influência r_m e zero depois dele (Randolph e Wroth, 1979); ξ é a parte que
/// a rigidez da estaca vizinha deixa passar (Mylonakis e Gazetas, 1998).
/// </summary>
/// <param name="Id">Número do grupo.</param>
/// <param name="Nodes">Nós das cabeças das estacas.</param>
/// <param name="Diameter">Diâmetro da estaca (m).</param>
/// <param name="InfluenceRadius">Raio de influência r_m (m), por exemplo 2,5·L·(1 − ν).</param>
/// <param name="Interaction">Fator ξ, de 0 (estacas independentes) a 1.</param>
public sealed record PileGroup(int Id, IReadOnlyList<int> Nodes, double Diameter, double InfluenceRadius, double Interaction)
{
    /// <summary>Carga admissível de uma estaca (kN, serviço); nula = não informada.</summary>
    public double? Capacity { get; init; }

    /// <summary>Confere os valores do grupo; devolve os problemas (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        void Check(bool ok, string text)
        {
            if (!ok) errors.Add($"Grupo de estacas {Id}: {text}.");
        }

        Check(Nodes is { Count: >= 2 } && Nodes.Distinct().Count() == Nodes.Count, "informe dois ou mais nós, sem repetir");
        Check(Diameter > 0 && double.IsFinite(Diameter), "o diâmetro precisa ser maior que zero");
        Check(InfluenceRadius > Diameter / 2 && double.IsFinite(InfluenceRadius), "o raio de influência precisa ser maior que o raio da estaca");
        Check(Interaction is >= 0 and <= 1, "o fator de interação ξ vai de 0 a 1");
        Check(Capacity is null || Capacity > 0 && double.IsFinite(Capacity.Value), "a carga admissível precisa ser maior que zero");
        return errors;
    }

    /// <summary>Parte do recalque de uma estaca que chega a outra, à distância <paramref name="spacing"/> (m).</summary>
    public double Influence(double spacing) =>
        spacing >= InfluenceRadius ? 0 : Interaction * Math.Log(InfluenceRadius / spacing) / Math.Log(InfluenceRadius / (Diameter / 2));

    /// <summary>
    /// Rigidez vertical do grupo (kN/m), na ordem dos nós: inversa da flexibilidade [ξ·ψ(s_ij)] / k. Nula quando a
    /// flexibilidade não é definida positiva (estacas perto demais para o método).
    /// </summary>
    public double[,]? Stiffness(IReadOnlyList<Node> heads, double pileStiffness)
    {
        var n = heads.Count;
        var a = new double[n, n];
        var inverse = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
                a[i, j] = i == j ? 1 : Influence(Math.Sqrt(Math.Pow(heads[i].X - heads[j].X, 2) + Math.Pow(heads[i].Y - heads[j].Y, 2)));
            inverse[i, i] = pileStiffness;
        }

        // Gauss-Jordan sem troca de linhas: numa matriz definida positiva todos os pivôs são positivos.
        for (var p = 0; p < n; p++)
        {
            var pivot = a[p, p];
            if (!(pivot > 1e-9)) return null;
            for (var j = 0; j < n; j++) (a[p, j], inverse[p, j]) = (a[p, j] / pivot, inverse[p, j] / pivot);
            for (var i = 0; i < n; i++)
            {
                if (i == p || a[i, p] is not (var factor and not 0)) continue;
                for (var j = 0; j < n; j++) (a[i, j], inverse[i, j]) = (a[i, j] - factor * a[p, j], inverse[i, j] - factor * inverse[p, j]);
            }
        }

        return inverse;
    }
}
