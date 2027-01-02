using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Força horizontal em guarda-corpo de varanda, escada ou mezanino (NBR 6120:2019, 6.3, Tabela 12): F kN/m a 1,1 m do piso, na
/// viga de borda onde o guarda-corpo se apoia. Vai como carga horizontal uniforme para fora do prédio mais a torção que o braço
/// dá, m = F·h em torno do eixo da viga (o momento de r × F, r = h para cima). Tomar o piso no eixo da viga fica a favor da
/// segurança só quando o eixo está abaixo do piso acabado; a altura pode ser informada.
/// </summary>
public static class BarrierLoadEdits
{
    /// <summary>
    /// Cargas do guarda-corpo nas barras dadas. "Para fora" sai do centro, em planta, dos nós do modelo; barra vertical ou que
    /// passa pelo centro fica de fora.
    /// </summary>
    public static IReadOnlyList<object> Loads(ModelDocument d, IEnumerable<int> members, double force, double height, double vertical = 0)
    {
        var points = d.Nodes.Values.Select(n => (n.X, n.Y)).ToList();
        var (cx, cy) = ((points.Min(p => p.X) + points.Max(p => p.X)) / 2, (points.Min(p => p.Y) + points.Max(p => p.Y)) / 2);
        var list = new List<object>();
        foreach (var m in members.Distinct().Order().Where(d.Members.ContainsKey).Select(id => d.Members[id]))
        {
            var (dx, dy) = (m.End.X - m.Start.X, m.End.Y - m.Start.Y);
            var plan = Math.Sqrt(dx * dx + dy * dy);
            if (plan < 1e-6 || plan < 0.5 * m.Length)
                continue; // pilar ou barra íngreme: o guarda-corpo não se apoia nela assim
            var (nx, ny) = (dy / plan, -dx / plan);
            var side = nx * ((m.Start.X + m.End.X) / 2 - cx) + ny * ((m.Start.Y + m.End.Y) / 2 - cy);
            if (Math.Abs(side) < 1e-6)
                continue;
            if (side < 0)
                (nx, ny) = (-nx, -ny);
            // Carga vertical na borda da sacada (NBR 6120:2019, Tabela 10, nota de balcões e varandas), para baixo.
            if (vertical > 0)
                list.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -vertical));
            // Força F·n e momento h·(ẑ × n)·F = h·F·(−ny, nx, 0), nas direções globais.
            foreach (var (dir, f, t) in new[] { (LoadDirection.GlobalX, nx, -ny), (LoadDirection.GlobalY, ny, nx) })
            {
                if (Math.Abs(f) > 1e-12)
                    list.Add(new MemberUniformLoad(m, dir, force * f));
                if (Math.Abs(t) > 1e-12)
                    list.Add(new MemberDistributedMoment(m, dir, height * force * t, height * force * t));
            }
        }

        return list;
    }

    /// <summary>Põe o guarda-corpo nas barras, no caso <paramref name="caseName"/> (criado como variável, se faltar).</summary>
    public static EditCommand Put(IReadOnlyCollection<int> members, string caseName, double force, double height = 1.1, double vertical = 0) =>
        new("edit.barrierLoad", d =>
        {
            if (members.Count == 0 || caseName.Trim().Length == 0 || !(force > 0) || !double.IsFinite(force) || !(height >= 0) || !double.IsFinite(height) || !(vertical >= 0) || !double.IsFinite(vertical))
                return d;
            var loads = Loads(d, members, force, height, vertical);
            if (loads.Count == 0)
                return d;
            var i = d.LoadCases.FindIndex(c => string.Equals(c.Name, caseName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (i < 0)
            {
                i = d.LoadCases.Count;
                d = d with
                {
                    LoadCases = d.LoadCases.Add(new LoadCaseEntry(d.NextLoadCaseKey, caseName.Trim(), false, 1.0, ImmutableList<object>.Empty) { Nature = LoadNature.Variable }),
                    NextLoadCaseKey = d.NextLoadCaseKey + 1,
                };
            }

            var c = d.LoadCases[i];
            return d with { LoadCases = d.LoadCases.SetItem(i, c with { Loads = c.Loads.AddRange(loads) }) };
        }, members.Count);
}
