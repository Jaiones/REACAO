using System.Globalization;
using System.Text;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Results;

/// <summary>
/// Resultados dos casos e combinações em CSV para planilha: deslocamentos dos nós, reações de apoio e esforços nas
/// seções que os diagramas leem (<see cref="ResultSampler.Stations"/>). Ponto e vírgula e decimal com vírgula, como
/// o Excel em português abre; linhas que começam com <c>#</c> separam as três tabelas (o <c>LoadTableCsv</c> também as
/// ignora). Unidades do núcleo (m, rad, kN, kN·m) e sinais de <c>docs/convencoes.md</c>; esforços nos eixos locais.
/// </summary>
public static class ResultsCsv
{
    private static readonly CultureInfo Decimal = CultureInfo.GetCultureInfo("pt-BR");

    public static string Write(SceneModel scene, ResultSet set)
    {
        // A envoltória sai das combinações e os modos não têm esforços: ficam fora.
        var states = set.States.Where(s => s.Kind is ResultKind.Case or ResultKind.Combination && s.State is not null).ToList();
        var sb = new StringBuilder();
        string F(double v) => v.ToString("G10", Decimal);
        void Line(params object[] cells) => sb.Append(string.Join(';', cells.Select(c => c switch
        {
            double d => F(d),
            string t when t.IndexOfAny([';', '"', '\n']) >= 0 => '"' + t.Replace("\"", "\"\"") + '"',
            _ => c.ToString(),
        }))).Append('\n');

        sb.Append("# Deslocamentos dos nós (m, rad)\n");
        Line("estado", "no", "ux", "uy", "uz", "rx", "ry", "rz");
        foreach (var st in states)
            foreach (var n in scene.Nodes)
                if (Try(() => st.State!.Displacement(n.Id)) is { } d)
                    Line(st.Name, n.Id, d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz);

        sb.Append("# Reações de apoio (kN, kN·m)\n");
        Line("estado", "no", "fx", "fy", "fz", "mx", "my", "mz");
        foreach (var st in states)
            foreach (var s in scene.Supports)
                if (Try(() => st.State!.Reaction(s.NodeId)) is { } r)
                    Line(st.Name, s.NodeId, r.Fx, r.Fy, r.Fz, r.Mx, r.My, r.Mz);

        sb.Append("# Esforços nas barras (kN, kN·m), eixos locais\n");
        Line("estado", "barra", "x", "n", "vy", "vz", "t", "my", "mz");
        foreach (var st in states)
            foreach (var m in scene.Members)
                foreach (var x in ResultSampler.Stations(st, m))
                    if (ResultSampler.ForcesAt(st, m.Id, x) is { Max: var f })
                        Line(st.Name, m.Id, x, f.N, f.Vy, f.Vz, f.T, f.My, f.Mz);

        return sb.ToString();
    }

    private static T? Try<T>(Func<T> read) where T : class
    {
        try
        {
            return read();
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }
}
