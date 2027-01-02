using System.Globalization;
using System.Text;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.Editor.Reports;

/// <summary>
/// Folha de esforços de uma barra (pedido do coordenador, 26/12): no mesmo lugar, os diagramas na combinação que governa,
/// a verificação por extenso e as ligações e fundações das duas pontas, tirados do memorial já montado (os mesmos números).
/// </summary>
public static class MemberSheet
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static string E(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>HTML autossuficiente da folha; nulo quando a barra não existe no modelo.</summary>
    public static string? Html(StructuralModel model, ResultSet set, ApostilaDocument memorial, int memberId)
    {
        if (model.Members.FirstOrDefault(m => m.Id == memberId) is not { } member)
            return null;
        var technical = memorial with { Level = ApostilaLevel.Technical };
        var element = memorial.Elements.FirstOrDefault(e => e.Member == memberId);
        var ends = new HashSet<int> { member.Start.Id, member.End.Id };
        var atEnds = memorial.Elements.Where(e => e.Member is null && e.Node is int n && ends.Contains(n)).OrderBy(e => e.Node).ToList();
        var h = new StringBuilder(Head($"Barra {memberId} — folha de esforços"));
        h.Append("<h1>").Append(E($"Barra {memberId} ({member.Section.Name}, {member.Material.Name})")).Append("</h1><p>")
            .Append(E($"{MemorialFigures.TypeOf(member)}, {member.Length.ToString("0.##", PtBr)} m, do nó {member.Start.Id} ao nó {member.End.Id}.")).Append("</p>");

        h.Append("<h2>Esforços</h2>");
        var combination = element?.Governing?.Combination;
        var state = set.States.FirstOrDefault(s => s.Name == combination && (s.State is not null || s.Envelope is not null))
            ?? set.States.FirstOrDefault(s => s.State is not null && s.Kind == ResultKind.Combination)
            ?? set.States.FirstOrDefault(s => s.State is not null);
        if (state is not null && MemorialFigures.Diagram(member, state, $"Barra {memberId}: N, V e M",
                combination == state.Name ? $"Combinação {state.Name}, a que governa a verificação." : $"Combinação {state.Name} (a barra não tem verificação que governe).") is { } svg)
            h.Append("<figure>").Append(svg).Append("</figure>");
        else
            h.Append("<p>Sem esforços desta barra no último cálculo.</p>");

        if (Reinforcement(model, set, member) is { } rebar)
            h.Append("<h2>Armadura adotada</h2>").Append(rebar);

        h.Append("<h2>Verificação</h2>");
        if (element is null)
            h.Append("<p>A barra não foi verificada (sem norma de dimensionamento para o material ou sem combinação última).</p>");
        else
        {
            h.Append("<p>").Append(E(element.Governing is { } g
                ? $"Aproveitamento {g.Utilization.ToString("0.00", PtBr)} ({g.Title}), combinação {g.Combination}; {Status(element)}."
                : $"{Status(element)}.")).Append("</p>");
            h.Append(technical.ElementHtml(element));
        }

        h.Append("<h2>Ligações e fundações das pontas</h2>");
        if (atEnds.Count == 0)
            h.Append("<p>").Append(E($"Nenhuma ligação nem fundação verificada nos nós {member.Start.Id} e {member.End.Id}.")).Append("</p>");
        foreach (var e in atEnds)
        {
            h.Append("<p>").Append(E($"Nó {e.Node}: {e.Name} — " + (e.Governing is { } g ? $"aproveitamento {g.Utilization.ToString("0.00", PtBr)}, {Status(e)}." : $"{Status(e)}."))).Append("</p>");
            h.Append(technical.ElementHtml(e));
        }

        return h.Append("</body></html>").ToString();
    }

    /// <summary>
    /// Folha da laje: as linhas dela em todas as tabelas do memorial (flexão, flecha e fissuração, nervuras, protensão),
    /// com a armadura adotada (a editada no arquivo, formato 34, ou a do dimensionamento); nulo quando a laje não existe.
    /// </summary>
    public static string? SlabHtml(StructuralModel model, ApostilaDocument memorial, int plateId)
    {
        if (model.Plates.FirstOrDefault(p => p.Id == plateId) is not { } plate)
            return null;
        var label = SlabChecks.NameOf(model, plate) is { Length: > 0 } named ? named : $"L{plate.Id}";
        var h = new StringBuilder(Head($"Laje {label} — folha de esforços"));
        h.Append("<h1>").Append(E($"Laje {label} ({(plate.Thickness * 100).ToString("0.#", PtBr)} cm, {plate.Material.Name})")).Append("</h1>");

        h.Append("<h2>Armadura adotada</h2><p>");
        string Bars(string face, SlabBars? b) => b is null ? "" : $"{face} φ {(b.Diameter * 1000).ToString("0.#", PtBr)} c/ {(b.Spacing * 100).ToString("0.#", PtBr)} cm; ";
        h.Append(E(model.SlabReinforcements.FirstOrDefault(r => r.Plate == plateId) is { } r
            ? "Editada no arquivo: " + (Bars("inferior x", r.BottomX) + Bars("inferior y", r.BottomY) + Bars("superior x", r.TopX) + Bars("superior y", r.TopY)).TrimEnd(' ', ';')
                + ". As faces sem armadura editada seguem o dimensionamento (tabela de flexão abaixo)."
            : "Escolhida pelo dimensionamento: a armadura de cada face e direção está na tabela de flexão abaixo.")).Append("</p>");

        var found = false;
        foreach (var chapter in memorial.Opening.Concat(memorial.Chapters))
            foreach (var t in chapter.Tables)
            {
                var rows = t.Rows.Select((row, i) => (row, i)).Where(x => x.row.Count > 0 && x.row[0] == label).ToList();
                if (rows.Count == 0)
                    continue;
                found = true;
                h.Append("<h2>").Append(E(t.Title)).Append("</h2><table><thead><tr>");
                foreach (var c in t.Header)
                    h.Append("<th>").Append(E(c)).Append("</th>");
                h.Append("</tr></thead><tbody>");
                foreach (var (row, i) in rows)
                {
                    h.Append(t.Failing.Contains(i) ? "<tr class=\"falha\">" : "<tr>");
                    foreach (var c in row)
                        h.Append("<td>").Append(E(c)).Append("</td>");
                    h.Append("</tr>");
                }

                h.Append("</tbody></table>");
            }

        if (!found)
            h.Append("<p>").Append(E("A laje não aparece nas tabelas do memorial: sem resultado de casca no último cálculo ou sem norma de concreto para o material.")).Append("</p>");
        return h.Append("</body></html>").ToString();
    }

    private static string Head(string title) =>
        "<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><title>" + E(title) + "</title>"
        + "<style>body{font-family:sans-serif;max-width:60em;margin:auto}table{border-collapse:collapse;margin:.4em 0}td,th{border:1px solid #999;padding:2px 6px}"
        + ".falha{color:#b00}.pendente{color:#a65f00}details{margin-left:1em}.formula{font-family:serif;font-style:italic}figure{margin:6px 0}</style></head><body>";

    /// <summary>
    /// Armadura da viga ou do pilar de concreto como o módulo Concreto detalha (a editada no arquivo, formato 26, ou a
    /// escolhida pelo dimensionamento), com as verificações de detalhamento; nulo fora do concreto.
    /// </summary>
    private static string? Reinforcement(StructuralModel model, ResultSet set, Member member)
    {
        string N(double v, string f = "0.##") => double.IsFinite(v) ? v.ToString(f, PtBr) : "—";
        string Bars(int count, double d) => $"{count} φ {N(d * 1000, "0.#")}";
        string Stirrups(double d, double s, int legs) => $"φ {N(d * 1000, "0.#")} c/ {N(s * 100, "0.#")} cm" + (legs > 2 ? $", {legs} ramos" : "");
        static Codes.Concrete.Detailing.AdoptedBars? A(BarSet? b) => b is null ? null : new(b.Count, b.Diameter);
        var saved = model.Reinforcements.FirstOrDefault(r => r.Member == member.Id);
        var stirrups = saved?.Stirrups is { } st ? new Codes.Concrete.Detailing.AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null;
        var origin = saved is null ? "escolhida pelo dimensionamento" : "editada no arquivo";
        var forces = new ResultDesignForces(set);
        var h = new StringBuilder();
        IEnumerable<Codes.Concrete.Detailing.DetailingCheck> checks;
        try
        {
            if (Codes.Concrete.ConcreteMemberDesigner.DetailColumn(model, member.Id, forces, A(saved?.Longitudinal), stirrups) is { } c)
            {
                h.Append("<p>").Append(E($"Pilar {N(c.Width * 100, "0.#")} × {N(c.Height * 100, "0.#")} cm, cobrimento {N(c.Cover * 100, "0.#")} cm; armadura {origin}: "
                    + $"{Bars(c.Bars.Count, c.Bars.Diameter)} no contorno (As,nec = {N(c.RequiredArea * 1e4)} cm²), estribos {Stirrups(c.Stirrups.Diameter, c.Stirrups.Spacing, c.Stirrups.Legs)}"
                    + (Codes.Concrete.ConcreteMemberDesigner.ColumnRebars(model, member.Id, forces) is { } rebars && Codes.Concrete.ConcreteMemberDesigner.LapSpacing(rebars.Bars) is { } lap
                        ? $" (c/ {N(lap * 100, "0.#")} cm nos terços extremos da emenda do pé)." : "."))).Append("</p>");
                checks = c.Checks;
            }
            else if (Codes.Concrete.ConcreteMemberDesigner.DetailBeam(model, member.Id, forces, A(saved?.Bottom), A(saved?.Top), stirrups) is { } d)
            {
                h.Append("<p>").Append(E($"Viga {N(d.Width * 100, "0.#")} × {N(d.Height * 100, "0.#")} cm, cobrimento {N(d.Cover * 100, "0.#")} cm; armadura {origin}: "
                    + $"inferior {Bars(d.Bottom.Count, d.Bottom.Diameter)}" + (d.Top is { } t ? $", superior {Bars(t.Count, t.Diameter)}" : "")
                    + $", estribos {Stirrups(d.Stirrups.Diameter, d.Stirrups.Spacing, d.Stirrups.Legs)}"
                    + (Codes.Concrete.ConcreteMemberDesigner.BeamRebars(model, member.Id, forces)?.Bars.Where(b => b.Lap).Sum(b => b.Count) is > 0 and var laps ? $" (mais {laps} nas emendas)." : "."))).Append("</p>");
                h.Append("<table><thead><tr><th>Posição</th><th>Face</th><th>Quant.</th><th>φ (mm)</th><th>Início (m)</th><th>Fim (m)</th><th>Comprimento (m)</th></tr></thead><tbody>");
                // As barras no lugar, com os números da viga inteira: os da tela e do Revit.
                foreach (var b in Codes.Concrete.ConcreteMemberDesigner.RunOf(model, member.Id, forces)?.BarsIn(member.Id) ?? d.Result.Bars)
                    h.Append("<tr><td>").Append(E(b.Mark)).Append("</td><td>").Append(b.Bottom ? "inferior" : "superior").Append("</td><td>").Append(b.Quantity)
                        .Append("</td><td>").Append(N(b.Diameter * 1000, "0.#")).Append("</td><td>").Append(N(b.Start)).Append("</td><td>").Append(N(b.End))
                        .Append("</td><td>").Append(N(b.Length)).Append("</td></tr>");
                h.Append("</tbody></table>");
                checks = d.Result.Checks;
            }
            else
                return null;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        {
            return $"<p>{E("Não foi possível detalhar a armadura desta barra: " + ex.Message)}</p>";
        }

        h.Append("<table><thead><tr><th>Detalhamento</th><th>Item</th><th>Pede</th><th>Tem</th><th></th></tr></thead><tbody>");
        foreach (var c in checks)
        {
            var (scale, unit) = c.Unit == "m" ? (100.0, "cm") : (1.0, c.Unit);
            h.Append(c.Ok ? "<tr>" : "<tr class=\"falha\">").Append("<td>").Append(E(c.Title)).Append("</td><td>").Append(E(c.Item)).Append("</td><td>")
                .Append(E($"{N(c.Required * scale)} {unit}".Trim())).Append("</td><td>").Append(E(double.IsNaN(c.Provided) ? "—" : $"{N(c.Provided * scale)} {unit}".Trim()))
                .Append("</td><td>").Append(c.Ok ? "atende" : "não atende").Append("</td></tr>");
        }

        return h.Append("</tbody></table>").ToString();
    }

    private static string Status(ApostilaElement e) => e.Status switch
    {
        Codes.Design.CheckStatus.Ok when e.Pending => "atende com pendência",
        Codes.Design.CheckStatus.Ok => "atende",
        Codes.Design.CheckStatus.Fails => "não atende",
        _ => "não verificado",
    };
}
