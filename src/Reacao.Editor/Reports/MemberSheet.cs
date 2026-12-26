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
        var h = new StringBuilder();
        h.Append("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><title>").Append(E($"Barra {memberId} — folha de esforços")).Append("</title>")
            .Append("<style>body{font-family:sans-serif;max-width:60em;margin:auto}table{border-collapse:collapse;margin:.4em 0}td,th{border:1px solid #999;padding:2px 6px}")
            .Append(".falha{color:#b00}.pendente{color:#a65f00}details{margin-left:1em}.formula{font-family:serif;font-style:italic}figure{margin:6px 0}</style></head><body>");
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

    private static string Status(ApostilaElement e) => e.Status switch
    {
        Codes.Design.CheckStatus.Ok when e.Pending => "atende com pendência",
        Codes.Design.CheckStatus.Ok => "atende",
        Codes.Design.CheckStatus.Fails => "não atende",
        _ => "não verificado",
    };
}
