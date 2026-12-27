namespace Reacao.Interop.Revit;

/// <summary>Qual barra de cada conjunto aparece na planta da laje, para as medidas de uma não caírem sobre a outra.</summary>
public static class RevitBarChoice
{
    /// <summary>Uma opção para cada conjunto, com o menor custo entre todas: cada um escolhe a sua e repassa quando os outros mudam.</summary>
    /// <param name="options">Quantas opções tem cada conjunto; a primeira ganha no empate.</param>
    /// <param name="alone">Custo da opção sozinha: conjunto e opção.</param>
    /// <param name="clash">Custo entre as opções de dois conjuntos: conjunto e opção de um, conjunto e opção do outro.</param>
    public static int[] Pick(IReadOnlyList<int> options, Func<int, int, double> alone, Func<int, int, int, int, double> clash)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(alone);
        ArgumentNullException.ThrowIfNull(clash);
        var chosen = new int[options.Count];
        for (var (round, changed) = (0, true); changed && round < 8; round++)
        {
            changed = false;
            for (var i = 0; i < chosen.Length; i++)
            {
                var best = Enumerable.Range(0, options[i]).MinBy(o => alone(i, o) + Enumerable.Range(0, chosen.Length).Where(j => j != i).Sum(j => clash(i, o, j, chosen[j])));
                changed |= best != chosen[i];
                chosen[i] = best;
            }
        }

        return chosen;
    }
}
