using System.Globalization;
using Reacao.Catalogs;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Stairs;
using Reacao.Codes.Concrete.Tanks;

namespace Reacao.App.Modules.Concreto;

/// <summary>
/// Abas Escadas e Reservatórios do módulo Concreto: calculadoras avulsas; o lançamento da escada no modelo está em
/// ConcreteModuleViewModel.EscadaNoModelo.cs. A escada é o vão biapoiado de
/// <see cref="Stair.Design(IReadOnlyList{StairSegment}, double, double, double, ConcreteDesignParameters, double, double)"/>
/// (patamares e lance na horizontal); a parede do reservatório é a faixa de 1 m de <see cref="WaterTankWall"/>
/// sob a água, com o limite de fissura editável.
/// e a caixa inteira, o modelo de cascas de <see cref="Reacao.Editor.Results.WaterTankBox"/>;
/// shortcut: placas de reservatório que trabalham nas duas direções (WaterTankPlate) precisam dos momentos das cascas;
/// entram quando o módulo ler o caso hidrostático do modelo.
/// </summary>
public sealed partial class ConcreteModuleViewModel
{
    [ObservableProperty] private string _calcFck = "25";
    [ObservableProperty] private string _stairStartLanding = "1.2";
    [ObservableProperty] private string _stairFlight = "2.5";
    [ObservableProperty] private string _stairEndLanding = "0";
    [ObservableProperty] private string _stairRiser = "17";
    [ObservableProperty] private string _stairTread = "28";
    [ObservableProperty] private string _stairThickness = "12";
    [ObservableProperty] private string _stairFinish = "1";
    [ObservableProperty] private string _stairLive = "3";
    [ObservableProperty] private string _stairBar = "10";
    [ObservableProperty] private string _stairResult = "";
    [ObservableProperty] private string _tankHeight = "2";
    [ObservableProperty] private bool _tankPropped;
    [ObservableProperty] private string _tankThickness = "15";
    [ObservableProperty] private string _tankCover = "3";
    [ObservableProperty] private string _tankDiameter = "10";
    [ObservableProperty] private string _tankCrack = "0.1";
    [ObservableProperty] private string _tankResult = "";
    [ObservableProperty] private string _tankA = "3";
    [ObservableProperty] private string _tankB = "4";
    [ObservableProperty] private string _tankFloor = "15";
    [ObservableProperty] private string _tankBoxResult = "";

    private double Read(string text, bool allowZero = false)
    {
        var ok = double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v);
        return ok && (v > 0 || allowZero && v == 0) ? v : throw new FormatException(_l["concreteModule.calc.error"]);
    }

    private string N(double v, string f = "0.##") => v.ToString(f, _l.Culture);

    [RelayCommand]
    private void DesignStair()
    {
        try
        {
            var concrete = new ConcreteDesignParameters(Read(CalcFck));
            var (riser, tread) = (Read(StairRiser) / 100, Read(StairTread) / 100);
            var segments = new List<StairSegment>();
            if (Read(StairStartLanding, true) is > 0 and var a)
                segments.Add(StairSegment.Landing(a));
            segments.Add(new StairSegment(Read(StairFlight), riser, tread));
            if (Read(StairEndLanding, true) is > 0 and var b)
                segments.Add(StairSegment.Landing(b));
            var r = Stair.Design(segments, Read(StairThickness) / 100, Read(StairFinish, true), Read(StairLive, true), concrete);
            StairResult = _l.Format("concreteModule.stair.result", N(r.Alpha * 180 / Math.PI, "0.#"), N(r.Load), N(r.Md), N(r.Vd),
                N(r.Main.As * 1e4), N(r.Distribution * 1e4), N(r.VRd1),
                _l[r.ShearOk ? "concreteModule.calc.ok" : "concreteModule.stair.shearFails"])
                + (r.Main.ExceedsMaximum ? " " + _l["concreteModule.calc.thicker"] : "");
            // Serviço (frente Concreto, #945): flecha diferida e fissura na frequente, com o φ escolhido.
            var fck = Read(CalcFck);
            var s = Stair.Service(segments, Read(StairThickness) / 100, Read(StairFinish, true), Read(StairLive, true), concrete,
                Reacao.Catalogs.Materials.Concrete.FromFck(fck).ToCoreMaterial().ElasticModulus, r.Main.As, Read(StairBar) / 1000);
            StairResult += " " + _l.Format("concreteModule.stair.service", N(s.Deflection * 1000, "0.#"), N(s.DeflectionLimit * 1000, "0.#"),
                N(s.CrackWidth * 1000, "0.###"), N(s.CrackLimit * 1000, "0.#"), _l[s.Ok ? "concreteModule.calc.ok" : "concreteModule.stair.serviceFails"]);
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            StairResult = e.Message;
        }
    }

    [RelayCommand]
    private void DesignTankWall()
    {
        try
        {
            var concrete = new ConcreteDesignParameters(Read(CalcFck));
            var t = Read(TankThickness) / 100;
            var (phi, d) = (Read(TankDiameter) / 1000, t - Read(TankCover) / 100);
            var f = WaterTankWall.Forces(Read(TankHeight), TankPropped ? TankWallSupport.Propped : TankWallSupport.Cantilever);
            var limit = Read(TankCrack) / 1000;
            var wet = WaterTankWall.Steel(f.BaseMoment, t, d, phi, concrete, limit);
            var text = _l.Format("concreteModule.tank.result", N(f.BaseMoment), N(f.BaseShear), N(wet.As * 1e4), N(wet.Wk * 1000, "0.###"));
            var (vd, vrd1) = WaterTankWall.Shear(f.BaseShear, d, wet.As, concrete);
            text += " " + _l.Format("concreteModule.tank.shear", N(vd), N(vrd1), _l[vd <= vrd1 ? "concreteModule.calc.ok" : "concreteModule.wall.shearFails"]);
            if (f.SpanMoment > 0)
            {
                var dry = WaterTankWall.Steel(f.SpanMoment, t, d, phi, concrete, limit);
                text += " " + _l.Format("concreteModule.tank.span", N(f.SpanMoment), N(dry.As * 1e4), N(dry.Wk * 1000, "0.###"));
            }

            TankResult = text;
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            TankResult = e.Message;
        }
    }

    [RelayCommand]
    private async Task DesignTankBox()
    {
        try
        {
            var (a, b, water, wall, floor) = (Read(TankA), Read(TankB), Read(TankHeight), Read(TankThickness) / 100, Read(TankFloor) / 100);
            var (cover, phi, limit, fck, lid) = (Read(TankCover) / 100, Read(TankDiameter) / 1000, Read(TankCrack) / 1000, Read(CalcFck), TankPropped);
            var dead = 25 * floor + 1;
            TankBoxResult = _l["concreteModule.tankBox.running"];
            var r = await Task.Run(() => Reacao.Editor.Results.WaterTankBox.Design(a, b, water, lid, wall, floor, cover, phi, fck, dead, limit));
            string Side(Reacao.Editor.Results.TankSide s) => _l.Format("concreteModule.tankBox.side", N(s.As * 1e4), N(s.Moment), N(s.Tension), N(s.Wk * 1000, "0.###"));
            string Piece(string title, Reacao.Editor.Results.TankPiece p, string x, string y) => string.Join("\n", title,
                _l.Format("concreteModule.tankBox.inner", _l[x], Side(p.InnerX), _l[y], Side(p.InnerY)),
                _l.Format("concreteModule.tankBox.outer", _l[x], Side(p.OuterX), _l[y], Side(p.OuterY)),
                _l.Format("concreteModule.tankBox.shear", N(p.Vd), N(p.VRd1), _l[p.Vd <= p.VRd1 ? "concreteModule.calc.ok" : "concreteModule.wall.shearFails"]));
            const string h = "concreteModule.tankBox.horizontal", v = "concreteModule.tankBox.vertical";
            TankBoxResult = string.Join("\n\n", Piece(_l.Format("concreteModule.tankBox.wall", N(a)), r.WallA, h, v), Piece(_l.Format("concreteModule.tankBox.wall", N(b)), r.WallB, h, v),
                Piece(_l.Format("concreteModule.tankBox.floor", N(dead)), r.Floor, "concreteModule.tankBox.alongA", "concreteModule.tankBox.alongB"),
                (r.LidForce > 0 ? _l.Format("concreteModule.tankBox.lid", N(r.LidForce)) + " " : "") + _l["concreteModule.tankBox.notes"]);
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            TankBoxResult = e.Message;
        }
    }
}
