using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Memorial;

/// <summary>
/// Trilha da análise explicada com uma barra de exemplo (ADR 0019, item 4.3): rigidez local, passagem dos deslocamentos
/// dos nós para as pontas da barra, esforços nas pontas e o equilíbrio do caso. Os números são os do motor
/// (<see cref="MemberWalkthrough"/>); aqui só se escrevem os passos.
/// </summary>
public static class AnalysisExplanation
{
    private static readonly string[] Dofs = ["u", "v", "w", "θx", "θy", "θz"];
    private static readonly string[] Units = ["m", "m", "m", "rad", "rad", "rad"];
    private static readonly string[] Forces = ["N", "V_y", "V_z", "T", "M_y", "M_z"];
    private static readonly string[] ForceUnits = ["kN", "kN", "kN", "kN·m", "kN·m", "kN·m"];
    private static readonly string[] Resultants = ["F_x", "F_y", "F_z", "M_x", "M_y", "M_z"];

    /// <summary>Passos da barra de exemplo.</summary>
    public static CalcStep Trail(MemberWalkthrough w)
    {
        ArgumentNullException.ThrowIfNull(w);
        var root = new CalcStep { Id = "analise", Title = $"Barra {w.MemberId}, caso \"{w.LoadCase}\"" };

        root.Add(new CalcStep
        {
            Id = "analise.rigidez",
            Title = "Matriz de rigidez da barra nos eixos locais",
            Formula = "k (12×12): termos EA/L, 12EI/L³, 6EI/L², 4EI/L, 2EI/L e GJ/L",
            Symbols =
            [
                new("L", w.Length, "m", "comprimento"),
                new("EA", w.Rigidities[0], "kN", "rigidez axial"),
                new("EI_y", w.Rigidities[1], "kN·m²", "rigidez à flexão em torno de y local"),
                new("EI_z", w.Rigidities[2], "kN·m²", "rigidez à flexão em torno de z local"),
                new("GJ", w.Rigidities[3], "kN·m²", "rigidez à torção"),
            ],
            Books = [new("logan-2007", "eq. 5.5.3"), new("martha-2010", "cap. 4")],
            Comment = "Cada coluna de k é o conjunto de forças nas pontas que mantém a barra com um deslocamento unitário num grau de liberdade e zero nos outros."
                + (w.HasReleases ? " Esta barra tem liberação ou ligação semirrígida: as pontas soltas são eliminadas por condensação estática (k_c)." : string.Empty),
        });

        root.Add(new CalcStep
        {
            Id = "analise.deslocamentos",
            Title = "Deslocamentos das pontas nos eixos locais",
            Formula = "u = B·u_g",
            Symbols = Vector(w.LocalDisplacements, Dofs, Units, "deslocamento da ponta nos eixos locais"),
            Books = [new("logan-2007", "seção 5.5"), new("martha-2010", "cap. 7")],
            Comment = "O sistema global K·U = F, montado com a contribuição de todas as barras e com os apoios impostos, deu os deslocamentos dos nós (u_g). A matriz B gira esses deslocamentos para os eixos da barra e leva em conta os trechos rígidos.",
        });

        var forces = root.Add(new CalcStep
        {
            Id = "analise.esforcos",
            Title = "Esforços nas pontas da barra",
            Formula = "f = k_c·u + f_0",
            Symbols = Vector(w.EndForces, Forces, ForceUnits, "esforço na ponta, eixos locais"),
            Books = [new("martha-2010", "cap. 4")],
            Comment = "A parcela k_c·u vem dos deslocamentos; f_0 é a das cargas aplicadas na própria barra com as pontas travadas (engastamento perfeito).",
        });
        forces.Add(new CalcStep { Id = "analise.esforcos.elastica", Title = "Parcela dos deslocamentos, k_c·u", Symbols = Vector(w.ElasticForces, Forces, ForceUnits, "k_c·u") });
        forces.Add(new CalcStep { Id = "analise.esforcos.engastamento", Title = "Parcela de engastamento perfeito, f_0", Symbols = Vector(w.FixedEndForces, Forces, ForceUnits, "f_0") });

        var residual = w.AppliedLoads.Select((a, i) => a + w.Reactions[i]).ToArray();
        root.Add(new CalcStep
        {
            Id = "analise.equilibrio",
            Title = "Conferência do equilíbrio do caso",
            Formula = "Σ cargas + Σ reações = 0",
            Symbols = Resultants.Select((n, i) => new TrailSymbol(n, residual[i], i < 3 ? "kN" : "kN·m", $"resíduo (cargas {w.AppliedLoads[i]:G5}, reações {w.Reactions[i]:G5})")).ToList(),
            Comment = "Somando todas as cargas e todas as reações, sobra só o erro numérico: a estrutura está em equilíbrio.",
        });
        return root;
    }

    private static List<TrailSymbol> Vector(IReadOnlyList<double> values, string[] names, string[] units, string meaning) =>
        values.Select((v, i) => new TrailSymbol($"{names[i % 6]}_{(i < 6 ? "i" : "j")}", v, units[i % 6], $"{meaning} ({(i < 6 ? "início" : "fim")})")).ToList();
}
