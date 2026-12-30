using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Emenda do lance com o de cima, contada nas barras que vão para o Revit (<see cref="ConcreteMemberDesigner.ColumnRebars"/>).</summary>
/// <param name="Lap">Traspasse acima do piso, m.</param>
/// <param name="Continuing">Barras deste lance que sobem para emendar.</param>
/// <param name="Ending">Barras deste lance que param no piso.</param>
/// <param name="Starters">Esperas próprias, para as barras de cima que as daqui não atendem.</param>
/// <param name="StarterDiameter">Bitola das esperas próprias, m; zero sem elas.</param>
public sealed record ColumnJoint(double Lap, int Continuing, int Ending, int Starters, double StarterDiameter);

/// <summary>Lance de uma prumada. <c>Detail</c> nulo: o pilar não se detalha; as faces ficam NaN.</summary>
/// <param name="From">Face esquerda na vista (coordenada ao longo de <see cref="ColumnStackDetail.Along"/>), m.</param>
/// <param name="To">Face direita na vista, m.</param>
/// <param name="Edited">Barras longitudinais gravadas à mão.</param>
/// <param name="Interaction">Envoltória da seção com as barras adotadas e os esforços das combinações que podem ser a pior; nula quando não sai.</param>
/// <param name="MinimumSteel">As mínima de 17.3.5.3.1, m²; NaN sem ela na verificação.</param>
/// <param name="Joint">Emenda com o lance de cima; nula no último.</param>
public sealed record ColumnLift(int MemberId, double Bottom, double Top, double From, double To, ConcreteColumnDetail? Detail, bool Edited,
    ColumnInteraction? Interaction, double MinimumSteel, IReadOnlyList<RebarPlacement> Bars, ColumnJoint? Joint)
{
    /// <summary>Maior esforço contra a envoltória; NaN sem ela.</summary>
    public double Utilization => Interaction?.Points is [var worst, ..] ? worst.Utilization : double.NaN;
}

/// <summary>Prumada detalhada, de baixo para cima, vista de frente para a maior face do lance mais baixo.</summary>
/// <param name="Along">Direção horizontal da vista (unitária).</param>
/// <param name="Foundation">Fundação no pé; nula quando o modelo não tem.</param>
/// <param name="Starters">Barras da fundação que passam para dentro do pilar.</param>
public sealed record ColumnStackDetail(IReadOnlyList<ColumnLift> Lifts, Vector3 Along, Foundation? Foundation, IReadOnlyList<RebarPlacement> Starters);

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Prumadas dos pilares de concreto: os lances de cada uma, de baixo para cima, na ordem do número do lance mais baixo.
    /// Pilar inclinado fica sozinho.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<int>> ConcreteStacks(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var columns = model.Members.Where(m => IsConcrete(m.Material) && model.EffectiveDesign(m).Role == MemberRole.Column).Select(m => m.Id).ToHashSet();
        List<IReadOnlyList<int>> stacks = [.. Nbr6120Reduction.ColumnStacks(model)
            .Select(s => s.SegmentsTopDown.Select(m => m.Id).Where(columns.Contains).Reverse().ToList()).Where(s => s.Count > 0)];
        columns.ExceptWith(stacks.SelectMany(s => s));
        return [.. stacks.Concat(columns.Select(id => (IReadOnlyList<int>)[id])).OrderBy(s => s[0])];
    }

    /// <summary>Detalha a prumada (<see cref="ConcreteStacks"/>) com as armaduras gravadas ou, sem elas, as automáticas.</summary>
    public static ColumnStackDetail DetailStack(StructuralModel model, IReadOnlyList<int> memberIds, IDesignForces forces)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(memberIds);
        var frames = memberIds.Select(id => (Member: model.GetMember(id), Frame: ColumnFrame(model, id, forces))).ToList();
        var along = new Vector3(1, 0, 0);
        if (frames.Select(f => f.Frame).FirstOrDefault(f => f is not null) is { } first)
        {
            var (b, h) = (first.Detail.Width, first.Detail.Height);
            var side = Flat((b >= h ? first.At(first.Bottom, b, 0) : first.At(first.Bottom, 0, h)) - first.At(first.Bottom, 0, 0));
            if (side.Length > 1e-9)
                along = side.Normalized();
        }

        var lifts = frames.Select(x =>
        {
            var (m, frame) = x;
            var (low, high) = (Math.Min(m.Start.Z, m.End.Z), Math.Max(m.Start.Z, m.End.Z));
            if (frame is not { Detail: var d })
                return new ColumnLift(m.Id, low, high, double.NaN, double.NaN, null, false, null, double.NaN, [], null);
            var middle = Vector3.Dot(frame.At(frame.Bottom, d.Width / 2, d.Height / 2), along);
            var half = d.Circle ? d.Width / 2 : new[] { (0.0, 0.0), (d.Width, 0.0) }
                .Max(c => Math.Abs(Vector3.Dot(frame.At(frame.Bottom, c.Item1, c.Item2), along) - middle));
            var bars = ColumnRebars(model, m.Id, forces)?.Bars ?? [];
            var main = bars.Where(r => r.Mark == "N1").ToList();
            var starters = bars.Where(r => r.Mark == "N4").ToList();
            // Barra que segue para cima tem o desvio e a espera além da reta do lance.
            var joint = d.Lap > 0 ? new ColumnJoint(d.Lap, main.Count(r => r.Points.Count > 2), main.Count(r => r.Points.Count <= 2),
                starters.Count, starters.Select(r => r.Diameter).FirstOrDefault()) : null;
            return new ColumnLift(m.Id, low, high, middle - half, middle + half, d, model.Reinforcements.Any(r => r.Member == m.Id && r.Longitudinal is not null),
                InteractionOf(model, m.Id, d, worstOnly: true),
                (d.Check.Trail.Symbols.FirstOrDefault(s => s.Name == "As,mín")?.Value ?? double.NaN) / 1e4, bars, joint);
        }).ToList();

        var lowest = frames[0].Member;
        var foot = lowest.Start.Z <= lowest.End.Z ? lowest.Start : lowest.End;
        var foundation = model.Foundations.FirstOrDefault(f => f.Columns.Any(c => c.Node == foot.Id));
        // A sapata associada tem as esperas dos dois pilares: ficam as que saem mais perto deste.
        double Away(Node n, Vector3 p) => Flat(new Vector3(n.X, n.Y, 0) - p).Length;
        IReadOnlyList<RebarPlacement> rising = foundation is null ? []
            : [.. (FoundationRebars(model, foundation.Id, forces)?.Bars ?? []).Where(r => r.Mark == $"F{foundation.Id}.E"
                && foundation.Columns.MinBy(c => Away(model.GetNode(c.Node), r.Points[^1]))!.Node == foot.Id)];
        return new(lifts, along, foundation, rising);
    }
}
