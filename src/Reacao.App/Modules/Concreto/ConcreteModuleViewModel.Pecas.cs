using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Concrete.Walls;

namespace Reacao.App.Modules.Concreto;

/// <summary>
/// Abas Muros e Consolos e furos do módulo Concreto: calculadoras avulsas, sem o modelo, sobre
/// <see cref="RetainingWall"/>, <see cref="Corbel"/>, <see cref="SocketFoundation"/> e <see cref="BeamHoles"/> (contas e fontes nos testes do Codes).
/// O fck é um só para as contas avulsas.
/// </summary>
public sealed partial class ConcreteModuleViewModel
{
    [ObservableProperty] private string _wallHeight = "3";
    [ObservableProperty] private string _wallStem = "25";
    [ObservableProperty] private string _wallToe = "0.6";
    [ObservableProperty] private string _wallHeel = "1.4";
    [ObservableProperty] private string _wallBase = "40";
    [ObservableProperty] private string _soilWeight = "18";
    [ObservableProperty] private string _soilFriction = "30";
    [ObservableProperty] private string _soilBaseFriction = "0.5";
    [ObservableProperty] private string _soilAllowable = "200";
    [ObservableProperty] private string _soilSurcharge = "10";
    [ObservableProperty] private string _wallMinOverturning = "2";
    [ObservableProperty] private string _wallMinSliding = "1.5";
    [ObservableProperty] private string _wallResult = "";
    [ObservableProperty] private string _corbelFd = "300";
    [ObservableProperty] private string _corbelHd = "60";
    [ObservableProperty] private string _corbelA = "25";
    [ObservableProperty] private string _corbelHanger = "5";
    [ObservableProperty] private string _corbelGammaN = "1.2";
    [ObservableProperty] private string _corbelB = "30";
    [ObservableProperty] private string _corbelH = "50";
    [ObservableProperty] private string _corbelD = "45";
    [ObservableProperty] private string _corbelBearing = "15";
    [ObservableProperty] private string _corbelCover = "3";
    /// <summary>Tipo de apoio da peça (0: a Hd digitada; depois, a ordem de <see cref="CorbelSupport"/>).</summary>
    [ObservableProperty] private int _corbelSupportIndex = 1 + (int)CorbelSupport.Elastomer;
    [ObservableProperty] private bool _corbelGerber;
    [ObservableProperty] private bool _corbelIndirect;
    [ObservableProperty] private string _corbelResult = "";

    [ObservableProperty] private string _socketNd = "600";
    [ObservableProperty] private string _socketMd = "90";
    [ObservableProperty] private string _socketVd = "30";
    [ObservableProperty] private string _socketH = "40";
    [ObservableProperty] private string _socketB = "40";
    [ObservableProperty] private string _socketEmbedment = "80";
    [ObservableProperty] private string _socketCollar = "80";
    [ObservableProperty] private string _socketWall = "20";
    [ObservableProperty] private string _socketGap = "5";
    [ObservableProperty] private string _socketGammaN = "1.2";
    /// <summary>Na ordem de <see cref="SocketInterface"/>.</summary>
    [ObservableProperty] private int _socketInterfaceIndex;
    [ObservableProperty] private string _socketText = "";
    [ObservableProperty] private string _holeSize = "10";
    [ObservableProperty] private string _holeToFace = "8";
    [ObservableProperty] private string _holeToSupport = "1.5";
    [ObservableProperty] private string _holeToNext = "";
    [ObservableProperty] private bool _holeInTension = true;
    [ObservableProperty] private string _holeBeamHeight = "60";
    [ObservableProperty] private string _holeCover = "3";
    [ObservableProperty] private string _holeResult = "";

    private string Verdict(bool ok) => _l[ok ? "concreteModule.calc.passes" : "concreteModule.calc.fails"];

    [RelayCommand]
    private void DesignWall()
    {
        try
        {
            var g = new RetainingWallGeometry(Read(WallHeight), Read(WallStem) / 100, Read(WallToe, true), Read(WallHeel, true), Read(WallBase) / 100);
            var soil = new RetainingSoil(Read(SoilWeight), Read(SoilFriction), Read(SoilBaseFriction), Read(SoilAllowable), Read(SoilSurcharge, true));
            var r = RetainingWall.Check(g, soil, new ConcreteDesignParameters(Read(CalcFck)),
                minOverturning: Read(WallMinOverturning), minSliding: Read(WallMinSliding));
            WallResult = _l.Format("concreteModule.wall.result", N(r.Ka, "0.###"), N(r.Overturning), Verdict(r.Overturning >= r.MinOverturning),
                N(r.Sliding), Verdict(r.Sliding >= r.MinSliding),
                double.IsInfinity(r.MaxPressure) ? "∞" : N(r.MaxPressure, "0"), Verdict(r.MaxPressure <= soil.AllowablePressure),
                N(r.StemMd), N(r.StemSteel * 1e4), N(r.ToeMd), N(r.ToeSteel * 1e4), N(Math.Abs(r.HeelMd)), N(r.HeelSteel * 1e4),
                _l[r.HeelMd >= 0 ? "concreteModule.wall.heelTop" : "concreteModule.wall.heelBottom"])
                + " " + _l.Format("concreteModule.wall.shear", N(r.StemVd), N(r.StemVRd1), N(r.ToeVd), N(r.ToeVRd1), N(r.HeelVd), N(r.HeelVRd1),
                    _l[r.ShearOk ? "concreteModule.calc.ok" : "concreteModule.wall.shearFails"])
                + " " + _l.Format("concreteModule.wall.bars", Bars(r.StemBars, r.StemMd), Bars(r.ToeBars, r.ToeMd), Bars(r.HeelBars, r.HeelMd), N(r.CrackLimit * 1000, "0.#"))
                + (r.StemBars is { } stem ? " " + _l.Format("concreteModule.wall.bend", N(stem.Bend * 100, "0"), Verdict(stem.Anchored)) : "")
                + " " + _l[g.Toe > 0 ? "concreteModule.wall.pending" : "concreteModule.wall.pendingOpening"];

            string Bars(WallBars? x, double md) => md == 0 ? "—" : x is null ? _l["concreteModule.wall.noBars"]
                : _l.Format("concreteModule.wall.bar", N(x.Diameter * 1000, "0.#"), N(x.Spacing * 100, "0"), N(x.Steel * 1e4), N(x.Crack * 1000), N(x.Distribution * 1e4));
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            WallResult = e.Message;
        }
    }

    [RelayCommand]
    private void DesignCorbel()
    {
        try
        {
            var concrete = new ConcreteDesignParameters(Read(CalcFck));
            var (fd, hd) = (Read(CorbelFd), Read(CorbelHd, true));
            var (a, b, h, d, p) = (Read(CorbelA) / 100, Read(CorbelB) / 100, Read(CorbelH) / 100, Read(CorbelD) / 100, Read(CorbelBearing) / 100);
            var gn = Read(CorbelGammaN);
            CorbelSupport? support = CorbelSupportIndex > 0 ? (CorbelSupport)(CorbelSupportIndex - 1) : null;
            var r = CorbelGerber ? Corbel.Gerber(fd, hd, a, Read(CorbelHanger) / 100, b, h, d, p, concrete, gammaN: gn, support: support)
                : Corbel.Design(fd, hd, a, b, h, d, p, concrete, CorbelIndirect, gammaN: gn, support: support);
            var layout = CorbelLayout.Of(r, a, b, h, d, p, Read(CorbelCover) / 100);
            CorbelResult = _l.Format("concreteModule.corbel.result", N(r.Tie), N(r.Lever * 100, "0.#"), N(r.TanTheta), Verdict(r.AngleOk),
                N(r.StrutStress / 1000, "0.#"), N(r.StrutLimit / 1000, "0.#"), Verdict(r.StrutOk),
                N(r.TieSteel * 1e4), N(r.Stitching * 1e4), N(r.Suspension * 1e4))
                + (r.VeryShort ? " " + _l["concreteModule.corbel.veryShort"] : "")
                + " " + _l.Format("concreteModule.corbel.horizontal", N(r.Horizontal))
                + (support is null && hd < Corbel.MinimumHorizontal(fd, CorbelSupport.Elastomer) ? " " + _l["concreteModule.corbel.noHorizontal"] : "")
                + "\n" + (layout is null ? _l["concreteModule.corbel.noLayout"] : _l.Format("concreteModule.corbel.layout", layout.Count, N(layout.Diameter * 1000, "0.#"),
                    layout.Layers, N(layout.Spacing * 100, "0.#"), layout.StitchCount, N(layout.StitchDiameter * 1000, "0.#"), N(layout.VerticalSteel * 1e4),
                    N(layout.EdgeDistance * 100, "0.#"), N(layout.Length * 100, "0"), N(layout.TipHeight * 100, "0")))
                + (layout is { } own && own.EffectiveDepth < d - 0.0005 ? " " + _l.Format("concreteModule.corbel.depth", N(own.EffectiveDepth * 100, "0.#"), N(d * 100, "0.#")) : "")
                + (layout is null ? "" : "\n" + _l.Format(CorbelGerber ? "concreteModule.corbel.anchorageGerber" : "concreteModule.corbel.anchorage", N(layout.TieAnchorage(r, concrete, false) * 100, "0"),
                    N(layout.TieAnchorage(r, concrete, true) * 100, "0"), N(layout.StitchPenetration(concrete) * 100, "0")));
        }
        catch (ArgumentException) when (Read(CorbelA) > Read(CorbelD))
        {
            CorbelResult = _l["concreteModule.corbel.long"];
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            CorbelResult = e.Message;
        }
    }

    [RelayCommand]
    private void DesignSocket()
    {
        try
        {
            var (kind, embedment) = ((SocketInterface)SocketInterfaceIndex, Read(SocketEmbedment) / 100);
            var r = SocketFoundation.Design(Read(SocketNd), Read(SocketMd, true), Read(SocketVd, true), Read(SocketH) / 100, Read(SocketB) / 100, embedment, Read(SocketWall) / 100,
                Read(SocketGap, true) / 100, kind, new ConcreteDesignParameters(Read(CalcFck)), gammaN: Read(SocketGammaN), collar: Read(SocketCollar) / 100);
            var keyed = kind == SocketInterface.Keyed;
            SocketText = _l.Format("concreteModule.socket.result", N(r.Eccentricity), N(r.MinimumEmbedment * 100, "0.#"), Verdict(embedment >= r.MinimumEmbedment - 1e-9),
                    N(r.WallStress / 1000, "0.#"), N(r.WallLimit / 1000, "0.#"), Verdict(r.WallOk))
                + (keyed ? "" : " " + _l.Format("concreteModule.socket.strut", N(r.TanBeta), Verdict(r.AngleOk), N(r.StrutStress / 1000, "0.#"), N(r.StrutLimit / 1000, "0.#"), Verdict(r.StrutOk)))
                + "\n" + _l.Format("concreteModule.socket.steel", N(Math.Max(r.Front, r.Rear)), N(r.HorizontalSteel * 1e4), N(embedment / 3 * 100, "0"), N(r.VerticalSteel * 1e4),
                    _l[keyed ? "concreteModule.socket.perWall" : "concreteModule.socket.perCorner"], N(r.HorizontalStirrups * 1e4), N(r.VerticalStirrups * 1e4))
                + "\n" + _l.Format(keyed ? "concreteModule.socket.lap" : "concreteModule.socket.anchorage", N(r.Anchorage * 100, "0"), N(r.Base));
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            SocketText = e.Message;
        }
    }

    [RelayCommand]
    private void CheckHole()
    {
        try
        {
            var next = string.IsNullOrWhiteSpace(HoleToNext) ? double.PositiveInfinity : Read(HoleToNext);
            var hole = new BeamHole(Read(HoleSize) / 100, Read(HoleToFace, true) / 100, Read(HoleToSupport, true), next, HoleInTension);
            var r = BeamHoles.Check(hole, Read(HoleBeamHeight) / 100, Read(HoleCover) / 100);
            HoleResult = !r.Allowed ? _l["concreteModule.hole.notAllowed"]
                : r.Exempt ? _l["concreteModule.hole.exempt"]
                : _l.Format("concreteModule.hole.check", string.Join("; ", r.Failed.Select(f => _l["concreteModule.hole." + f])));
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            HoleResult = e.Message;
        }
    }
}
