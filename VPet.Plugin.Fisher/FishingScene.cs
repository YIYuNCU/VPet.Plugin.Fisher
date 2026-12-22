using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static System.Math;

namespace VPet.Plugin.Fisher;

// All scene geometry is in the original 1536 × 1024 artwork coordinate system.
internal sealed class FishingScene : FrameworkElement
{
    static readonly string Art = Path.Combine(Path.GetDirectoryName(typeof(FishingScene).Assembly.Location), "Art");

    internal static BitmapSource Image(ContentSnapshot data, string name, int width)
    {
        if (string.IsNullOrEmpty(name)) return null;
        try
        {
            bool external = name.StartsWith("assets/", StringComparison.Ordinal);
            using var stream = external
                ? data.OpenImage(name) : File.OpenRead(Path.Combine(Art, name));
            if (stream == null) return null;
            if (external)
            {
                // Never magnify a narrow pack image into a very tall decoded surface.
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                width = Math.Min(width, frame.PixelWidth);
                stream.Position = 0;
            }
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = width;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            return null;
        }
    }

    // Measured tips and tangents. Feet are at (385,900) in all 26 built-in frames.
    readonly struct Pose(string name, double x, double y, double dx, double dy)
    {
        public readonly string Resource = "Pet/vup/" + name;
        public readonly Point Tip = new(x,y);
        public readonly Vector Direction = new(dx,dy);
    }
    static readonly Pose[][] Poses =
    [
        [new("P00_0.png", 0.72721, 0.75244, 0.94753, 0.31968), new("P00_1.png", 0.72721, 0.75244, 0.94753, 0.31968)],
        [new("P01_0.png", 0.61068, 0.12744, 0.8356, -0.54934), new("P01_1.png", 0.53711, 0.1084, 0.75831, -0.65189)],
        [new("P02_0.png", 0.00326, 0.14355, -0.87074, -0.49175), new("P02_1.png", 0.75586, 0.22559, 0.94199, -0.33565), new("P02_2.png", 0.75586, 0.22559, 0.94148, -0.33708)],
        [new("P03_0.png", 0.7168, 0.30908, 0.96649, -0.2567), new("P03_1.png", 0.7168, 0.30908, 0.96657, -0.25642), new("P03_2.png", 0.7168, 0.30908, 0.96649, -0.2567)],
        [new("P04_0.png", 0.7168, 0.30908, 0.96641, -0.25702), new("P04_1.png", 0.7168, 0.30908, 0.96606, -0.25832)],
        [new("P05_0.png", 0.66862, 0.12012, 0.85826, -0.51321), new("P05_1.png", 0.6224, 0.11133, 0.87265, -0.48835)],
        [new("P06_0.png", 0.7194, 0.4541, 0.91243, 0.40924), new("P06_1.png", 0.69401, 0.59961, 0.56318, 0.82633), new("P06_2.png", 0.64258, 0.53711, 0.3304, 0.94384)],
        [new("P07_0.png", 0.68945, 0.16748, 0.90687, -0.4214), new("P07_1.png", 0.63086, 0.13184, 0.86536, -0.50116), new("P07_2.png", 0.66406, 0.12842, 0.88131, -0.47254)],
        [new("P08_0.png", 0.72461, 0.77393, 0.93331, 0.35907), new("P08_1.png", 0.71745, 0.81641, 0.91753, 0.39767)],
        [new("P09_0.png", 0.71875, 0.77686, 0.9284, 0.37159), new("P09_1.png", 0.71159, 0.83154, 0.89722, 0.44159)],
        [new("AutoSit_0.png", 0.66081, 0.2749, 0.8669, -0.49849), new("AutoSit_1.png", 0.66081, 0.2749, 0.8669, -0.49849)],
    ];

    ContentSnapshot data;
    SiteDef site;
    BitmapSource background, landed;
    string pet, preference;
    readonly Dictionary<string, ActionClip> clips = new();
    readonly Dictionary<string, BitmapSource> images = new();
    readonly Queue<string> recent = new();
    double baseTip;
    int weather, attempts = -1, nibble = -1;
    double time, stateAt, castAt, nibbleAt, autoStart, duration, reel, charge;
    bool held, reduced, prediction, automatic;
    Phase state;
    FishingRound round;
    internal double StateAt => stateAt;
    internal bool LoadedScene => background != null;
    internal BitmapSource Frosted { get; private set; }

    internal Matrix SceneTransform
    {
        get
        {
            double scale = Max(ActualWidth/1536, ActualHeight/1024);
            double sx = Min(scale, ActualWidth/1110), sy = Min(scale, ActualHeight/860);
            return new(sx,0,0,sy,(ActualWidth-1536*sx)/2,(ActualHeight-1024*sy)/2);
        }
    }

    internal void Configure(ContentSnapshot snapshot, SiteDef location, int sky, string petId, Setting settings, ActionProtocol protocol)
    {
        weather = sky;
        reduced = settings.ReduceMotion;
        prediction = settings.ShowPredictionRing;
        if (site != location || data != snapshot)
        {
            site = location;
            background = Image(snapshot, site.Image, 1536);
            // A tiny, filtered copy of the painting supplies the frosted HUD without sampling each frame.
            Frosted = background == null ? null : new TransformedBitmap(background,new ScaleTransform(1d/12,1d/12));
            Frosted?.Freeze();
        }
        string preferred = settings.PreferredAction(petId);
        if (data == snapshot && pet == petId && preference == preferred) return;
        data = snapshot;
        pet = petId;
        preference = preferred;
        images.Clear();
        recent.Clear();
        clips.Clear();
        var selected = ActionProtocol.Select(data.Animations, pet, preferred);
        if (selected == null) return;
        foreach (var action in selected.Actions.EnumerateObject())
        {
            var clip = protocol.Resolve(selected, pet, action.Name);
            if (clip?.Frames.Length > 0) clips[action.Name] = clip;
        }
        if (clips.Count > 0) baseTip = (clips.GetValueOrDefault("wait") ?? clips.Values.First()).Frames[0].TipX;
    }

    internal void SyncAuto(FishingSession session, double now, bool reattach)
    {
        automatic = session.Running;
        if (reattach || session.AttemptDuration == 0 || attempts != session.Attempts || duration == 0)
        {
            reel = !reattach && duration > 0 && session.Attempts == attempts + 1 ? .85 : 0;
            landed = reel > 0 ? Image(data, session.LastCatchImage, 200) : null;
        }
        duration = session.AttemptDuration;
        attempts = session.Attempts;
        autoStart = now - session.AttemptElapsed;
    }

    internal void Update(FishingRound current, double now, bool pressing, double power)
    {
        round = current;
        if (state != round.State || (state == Phase.Ready && held != pressing))
        {
            if (state == Phase.Ready && round.Active) castAt = now;
            state = round.State;
            stateAt = now;
        }
        held = pressing;
        if (nibble != round.ActiveNibbleIndex)
        {
            nibble = round.ActiveNibbleIndex;
            nibbleAt = now;
        }
        time = now;
        charge = power;
        InvalidateVisual();
    }

    Pose Builtin()
    {
        double age = time - stateAt;
        if (automatic) return Poses[10][time % 3.6 < 3.4 ? 0 : 1];
        return state switch
        {
            Phase.Ready when held => Poses[1][age < .14 ? 0 : 1],
            Phase.Ready => Poses[0][time % 1.8 < 1.5 ? 0 : 1],
            Phase.Fighting when age < .22 => Poses[5][age < .11 ? 0 : 1],
            Phase.Fighting => Poses[6][round.Tension < 34 ? 0 : round.Tension < 67 ? 1 : 2],
            Phase.Caught => Poses[7][age < .22 ? 0 : age < .44 ? 1 : 2],
            Phase.Escaped or Phase.Broken => Poses[8][age < .25 ? 0 : 1],
            Phase.Retrieved => Poses[9][age < .16 ? 0 : 1],
            _ when time - castAt < .42 => Poses[2][Min(2,(int)((time - castAt) / .14))],
            _ when nibble >= 0 && time - nibbleAt < .30 => Poses[4][time - nibbleAt < .15 ? 0 : 1],
            _ => Poses[3][time % 2.4 < 1.4 ? 0 : time % 2.4 < 2.2 ? 1 : 2]
        };
    }

    ActionFrame External(bool fight)
    {
        if (clips.Count == 0 || (automatic && pet == "vup")) return null;
        ActionFrame Frame(string key, double age, bool hold = false)
        {
            if (!clips.TryGetValue(key, out var clip)) return null;
            double ms = age * 1000;
            if (clip.Loop)
            {
                int total = 0;
                foreach (var frame in clip.Frames) total += frame.Ms;
                ms %= total;
            }
            foreach (var frame in clip.Frames)
                if ((ms -= frame.Ms) < 0) return frame;
            return hold ? clip.Frames[^1] : null;
        }
        double age = time - stateAt;
        var chosen = automatic ? Frame(fight ? "reel" : "wait", time) : state switch
        {
            Phase.Ready => held ? Frame("charge", age, true) : Frame("ready", time),
            Phase.Fighting => Frame("hook", age) ?? Frame("reel", time),
            Phase.Caught => Frame("land", age, true),
            Phase.Escaped or Phase.Broken => Frame("miss", age, true),
            Phase.Retrieved => Frame("end", age, true),
            _ => Frame("cast", time - castAt) ?? (nibble >= 0 ? Frame("nibble", time - nibbleAt) : null) ?? Frame("wait", time)
        };
        return pet == "vup" ? chosen : chosen ?? Frame("wait", time) ?? Frame("reel", time);
    }

    static SolidColorBrush ColorBrush(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }
    static readonly Brush RainShade = ColorBrush("#28304460"), Fog = ColorBrush("#48EEFAFA"),
        Shine = ColorBrush("#AAFFFFFA"), Fish = ColorBrush("#2E094558"), Pink = ColorBrush("#D9FFCCDB"),
        Maple = ColorBrush("#DDEB6A26"), Dark = ColorBrush("#492E2B"), Red = ColorBrush("#FF6038"),
        Cream = ColorBrush("#FFF5CA"), Shadow = ColorBrush("#3EAB4C42"),
        SprintCue = ColorBrush("#FFF26A24"), ReleaseCue = ColorBrush("#FF52D4FF");
    static readonly Pen Line = new(ColorBrush("#BD264155"), 3), Tail = new(Fish, 7),
        Ripple = new(Brushes.FloralWhite,2.4), Ring = new(Brushes.White,3),
        RainPen = new(ColorBrush("#88FFFFFF"), 1.6), Target = new(Brushes.White, 3.5) { DashStyle = DashStyles.Dash };
    static readonly StreamGeometry Drizzle = Rain(75), Shower = Rain(180);
    static StreamGeometry Rain(int count)
    {
        var rain = new StreamGeometry();
        using (var context = rain.Open())
        {
            for (int i = 0; i < count; i++)
            {
                int x = i * 781 % 1536, y = i * 93 % 1040;
                context.BeginFigure(new(x,y), false, false);
                context.LineTo(new(x-2,y+14), true, false);
            }
        }
        rain.Freeze();
        return rain;
    }

    void Atmosphere(DrawingContext dc)
    {
        double t = time;
        if (weather is 2 or 3 or 4)
            dc.DrawRectangle(weather == 4 ? Fog : RainShade, null, new(0,0,1536,1024));
        if (reduced) return;
        if (weather is 2 or 3)
        {
            var rain = weather == 3 ? Shower : Drizzle;
            for (int i = -1; i <= 0; i++)
            {
                dc.PushTransform(new TranslateTransform(0, t*630%1040 + i*1040));
                dc.DrawGeometry(null, RainPen, rain);
                dc.Pop();
            }
        }
        for (int i = 0; i < 30; i++)
            dc.DrawEllipse(Shine,null,new(760+i*229%733,480+i*137%290),3+3*Sin(2*t+i),1);
        for (int i = 0; i < 3; i++)
        {
            double a = t*.39+2*i, x = 1020+195*Sin(a), y = 624+74*i+16*Cos(t+i);
            int sign = Cos(a)<0 ? -1 : 1;
            dc.DrawEllipse(Fish,null,new(x,y),33,8);
            dc.DrawLine(Tail,new(x-28*sign,y),new(x-46*sign,y+6*Sin(7*t)));
        }
        if (site.Id == "coast") return;
        for (int i = 0; i < 16; i++)
        {
            var p = new Point((i*233+t*45)%1620-30+26*Sin(t+i), (t*40+i*211)%1050);
            dc.PushTransform(new RotateTransform((t+i)*180/PI,p.X,p.Y));
            dc.DrawEllipse(site.Id=="creek" ? Maple : Pink,null,p,7,3);
            dc.Pop();
        }
    }

    static void Curve(DrawingContext dc, Pen pen, Point start, Point control, Point end)
    {
        var line = new StreamGeometry();
        using (var path = line.Open())
        {
            path.BeginFigure(start,false,false);
            path.QuadraticBezierTo(control,end,true,false);
        }
        dc.DrawGeometry(null,pen,line);
    }

    void Bamboo(DrawingContext dc, Point tip)
    {
        int offset = site.PetOffset;
        var grip = new Point(334,698+offset);
        var middle = new Point(610,385+offset);
        Point Along(double t) => new((1-t)*(1-t)*grip.X+2*t*(1-t)*middle.X+t*t*tip.X,
            (1-t)*(1-t)*grip.Y+2*t*(1-t)*middle.Y+t*t*tip.Y);
        dc.DrawEllipse(Shadow,null,new(357,700+offset),53,7);
        for (int j = 0; j < 3; j++)
        {
            Brush brush = j==0 ? Dark : j==1 ? Brushes.Peru : Cream;
            for (int i = 0; i < 16; i++)
            {
                double k = i/16d;
                dc.DrawLine(new Pen(brush,(16-j*6)*(1-.68*k)) { EndLineCap=PenLineCap.Round },Along(k),Along(k+.0625));
            }
        }
        for (double k=.18;k<1;k+=.19) dc.DrawLine(new Pen(Dark,17-10*k),Along(k),Along(k+.012));
        dc.DrawLine(new Pen(Dark,24),grip,new(409,611+offset));
        dc.DrawLine(new Pen(Brushes.Peru,13),grip,new(406,615+offset));
        dc.DrawEllipse(Brushes.DarkSlateGray,null,new(408,637+offset),23,23);
        dc.DrawEllipse(Brushes.Goldenrod,null,new(408,637+offset),16,16);
        dc.DrawEllipse(Brushes.DarkSlateGray,null,new(408,637+offset),9,9);
        dc.DrawLine(Tail,new(408,637+offset),new(422,647+offset));
        dc.DrawEllipse(Cream,null,new(422,647+offset),5,5);
    }

    void DrawBehaviorCue(DrawingContext dc, Point at, FishingRound current, double t)
    {
        bool warnedSprint = current.Warning == "sprint";
        bool warnedRelease = current.Warning == "release";
        bool sprint = warnedSprint || current.BehaviorWave > .35 && current.Warning == null;
        bool release = warnedRelease || current.BehaviorWave < -.35 && current.Warning == null;
        if (!sprint && !release) return;
        double pulse = reduced ? 0 : 3.5 * Sin(t * 14);
        dc.PushOpacity(current.Warning == null ? .78 : 1.0);
        if (sprint)
        {
            var center = new Point(at.X, at.Y - 82 - pulse);
            var border = new Pen(Brushes.White, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var fill = new Pen(SprintCue, 6.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            foreach (var pen in new[] { border, fill })
            {
                dc.DrawLine(pen, new(center.X, center.Y - 22), new(center.X, center.Y + 2));
                dc.DrawEllipse(null, pen, new Point(center.X, center.Y + 15), 1.5, 1.5);
            }
            for (int i = 0; i < 3; i++)
            {
                double side = at.X + (i - 1) * 20;
                double y = at.Y + 8 + i % 2 * 8;
                dc.DrawLine(new Pen(Brushes.White, 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                    new(side, y), new(side, y + 16));
                dc.DrawLine(new Pen(SprintCue, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                    new(side, y), new(side, y + 16));
            }
        }
        else
        {
            var border = new Pen(Brushes.White, 6.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var fill = new Pen(ReleaseCue, 3.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            for (int i = 0; i < 2; i++)
            {
                double y = at.Y - 76 + i * 12 + pulse;
                foreach (var pen in new[] { border, fill })
                {
                    dc.DrawLine(pen, new(at.X - 15, y), new(at.X, y + 12));
                    dc.DrawLine(pen, new(at.X, y + 12), new(at.X + 15, y));
                }
            }
        }
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (background == null || round == null || ActualWidth <= 0 || ActualHeight <= 0) return;
        var transform = SceneTransform;
        double sx = transform.M11;
        dc.PushTransform(new MatrixTransform(transform));
        dc.DrawImage(background,new Rect(0,0,1536,1024));
        Atmosphere(dc);

        double t = time, elapsed = Max(0,t-autoStart), left = duration-elapsed, strike = Min(1.8,duration*.33);
        bool returning = duration>0 && elapsed<reel;
        bool fight = duration>0 ? !returning && left<=strike*.72 : state==Phase.Fighting;
        bool bite = duration>0 ? !returning && !fight && left<=strike : state==Phase.Bite;
        bool test = duration>0 ? left<strike*1.35 : round.TestingBait;
        double bend = fight ? .95*(automatic ? 57+23*Sin(t*11) : round.Tension) : 0;
        double sinceCast = duration>0 ? elapsed-reel : t-castAt;
        double u = returning ? (1+Cos(PI*elapsed/reel))/2 : duration>0 || round.Active ? Clamp(sinceCast/.42,0,1) : 0;
        double lift = duration<=0 ? 0 : returning ? 80*Sin(PI*elapsed/reel) : 45*Sin(PI*u);
        var ext = External(fight);
        var pose = Builtin();
        var resource = ext?.Resource ?? (pet=="vup" ? pose.Resource : null);
        BitmapSource image = null;
        if (resource != null && !images.TryGetValue(resource,out image))
        {
            // Bound decoded animation memory even for large third-party packs.
            if (recent.Count == 8) images.Remove(recent.Dequeue());
            recent.Enqueue(resource);
            images[resource] = image = Image(data,resource,768);
        }
        Point tip;
        double waterX;
        if (image != null)
        {
            double h = 1024*.48, w = h*image.PixelWidth/image.PixelHeight;
            double dx = site.PetPlaceX-(ext?.FeetX ?? 385d/1536)*w;
            double dy = site.PetPlaceY-(ext?.FeetY ?? 900d/1024)*h;
            dc.DrawImage(image,new(dx,dy,w,h));
            tip = new(dx+(ext?.TipX ?? pose.Tip.X)*w,dy+(ext?.TipY ?? pose.Tip.Y)*h);
            waterX = dx+(ext==null ? Poses[3][0].Tip.X : baseTip)*w;
        }
        else
        {
            tip = new(805-bend*.36-lift*.6,398+bend+site.PetOffset*.4-lift);
            waterX = 805;
            Bamboo(dc,tip);
        }
        double power = automatic ? .5 : state==Phase.Ready ? charge : round.CastPower;
        double limit = 768+ActualWidth/sx*.44;
        double targetX = waterX+260+Max(0,Min(limit,waterX+560)-waterX-260)*power;
        double targetY = 704-128*power;
        double x = Min(limit,tip.X+(targetX-tip.X)*u+(fight ? Sin(t*3)*20+round.BehaviorWave*24 : 0));
        double bob = fight ? bend*.12+Sin(t*3)*3+round.BehaviorWave*8 : test ? Sin(t*30)*10 : Sin(t*3)*4;
        double y = tip.Y+124+(targetY+bob-tip.Y-124)*u-(returning ? 65 : 150)*Sin(u*PI);
        var end = new Point(x,y-17);
        var control = fight && ext==null && image!=null
            ? tip+pose.Direction*Min(80,(end-tip).Length*.16)
            : new Point((x+tip.X)/2,(y+tip.Y)/2+(fight ? 90-42*bend/95 : 72));
        Curve(dc,Line,tip,control,end);
        if (state==Phase.Ready && held && prediction)
        {
            dc.DrawEllipse(null,Target,new(targetX,targetY+8),42+3*Sin(t*4),14);
            dc.DrawEllipse(null,Ring,new(targetX,targetY+8),10,10);
        }
        if (u==1 && !returning)
        {
            for (int i=0;i<3;i++)
            {
                double k = (sinceCast/2.1+i/3d)%1;
                dc.PushOpacity(.92*(1-k));
                dc.DrawEllipse(null,Ripple,new(x,y),10+66*k,3+13*k);
                dc.Pop();
            }
            dc.DrawEllipse(Shadow,null,new(x,y+9),6,14);
        }
        if (bite)
        {
            dc.DrawEllipse(Red,null,new(x,y-60),27,27);
            dc.DrawRoundedRectangle(Brushes.White,null,new(x-3,y-76,6,20),2,2);
            dc.DrawEllipse(Brushes.White,null,new(x,y-49),3.5,3.5);
        }
        else
        {
            dc.DrawEllipse(Dark,null,new(x,y-14),10,20);
            dc.DrawEllipse(Red,null,new(x,y-14),8,18);
            dc.DrawEllipse(Cream,null,new(x,y-9),8,6);
            dc.DrawEllipse(Brushes.White,null,new(x-3,y-23),2,5);
        }
        if (fight) DrawBehaviorCue(dc, new Point(x, y), round, t);
        if (returning && landed!=null)
        {
            double p = elapsed/reel, s = 170d/Max(landed.PixelWidth,landed.PixelHeight);
            double w = landed.PixelWidth*s, h = landed.PixelHeight*s;
            dc.PushOpacity(Min(1,(1-p)*5));
            dc.PushTransform(new RotateTransform(15*Sin(p*16),x,y+42));
            dc.DrawImage(landed,new(x-w/2,y+42-h/2,w,h));
            dc.Pop();
            dc.Pop();
        }
        dc.Pop();
    }
}
