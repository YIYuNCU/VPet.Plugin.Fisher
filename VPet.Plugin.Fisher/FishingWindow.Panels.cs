using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace VPet.Plugin.Fisher;

public partial class FishingWindow
{
    string panel, returnTo;
    bool CanTrade => !session.ReadOnly && (Idle || (session.Running && session.Pause != PauseReason.None));
    readonly HashSet<Guid> selection = [];
    string sort = "按时间";

    static TextBlock Label(string text, double size = 14, bool bold = false) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5,3,5,3)
    };

    Button ButtonFor(object content, Action action, bool primary = false)
    {
        var button = new Button { Content = content, Style = (Style)FindResource(primary ? "PrimaryButton" : "Tile") };
        button.Click += (_, _) =>
        {
            if (!closed && button.IsEnabled && button.IsVisible) action();
        };
        return button;
    }

    static Border Card(UIElement content) => new()
    {
        Child = content, Background = Brushes.White, CornerRadius = new CornerRadius(10),
        Margin = new Thickness(4), Padding = new Thickness(9)
    };

    static WrapPanel Row(params UIElement[] items)
    {
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    Image Picture(string path, int width, int height) => new()
    {
        Source = FishingScene.Image(Data,path,width*2), Width = width, Height = height, Stretch = Stretch.Uniform
    };

    void OpenPanel(object sender, RoutedEventArgs args)
    {
        if (held || panel != null) return;
        ShowPanel((string)((Button)sender).Tag);
    }

    void BeginPanel(string key, string title, int width, bool refresh = false)
    {
        panel = key;
        PanelTitle.Text = title;
        Dialog.Width = width;
        Dialog.BorderBrush = Brushes.Black;
        Dialog.BorderThickness = new Thickness(settings.HighContrastHints ? 3 : 0);
        Body.Children.Clear();
        Playfield.IsEnabled = false;
        Playfield.Effect ??= new BlurEffect { Radius = 7, RenderingBias = RenderingBias.Performance };
        Overlay.Visibility = Visibility.Visible;
        if (!refresh)
        {
            Scroll.ScrollToTop();
            ClosePanel.Focus();
            if (!settings.ReduceMotion) Dialog.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromSeconds(.19)));
        }
    }

    void HidePanel()
    {
        panel = null;
        Overlay.Visibility = Visibility.Collapsed;
        Playfield.Effect = null;
        Playfield.IsEnabled = true;
        Body.Children.Clear();
    }

    void Dismiss(object sender, RoutedEventArgs e)
    {
        switch (panel)
        {
            case "Story": EndStory(true); return;
            case "Confirm": ShowPanel(returnTo); return;
            case "OrderSubmit": ShowPanel("Order"); return;
            case "Refusal": case null: CancelInput(); return;
            case "Result":
                Emit("end");
                Actions.Cancel();
                held = false;
                unlock = Now+.35;
                result = null;
                session.ResetManual();
                break;
        }
        HidePanel();
        RefreshInfo();
    }

    void ShowPanel(string key, bool refresh = false)
    {
        switch (key)
        {
            case "Site": case "Rod": case "Bait": case "Book": Choices(key); break;
            case "Mode": Modes(); break;
            case "Diary": Diary(refresh); break;
            case "Shop": Shop(refresh); break;
            case "Bag": Bag(refresh); break;
            case "Auto": SetupAuto(); break;
            case "Order": Orders(refresh); break;
            case "OrderSubmit": OrderDetail(refresh); break;
            case "Result":
                BeginPanel(key,Tr(result != null ? "钓鱼成功" : round.State == Phase.Caught ? "渔获未保存" :
                    round.State == Phase.Retrieved ? "已收竿" : "鱼儿跑了"),332);
                if (result != null)
                {
                    var fish = round.Target;
                    var image = Picture(fish.Image,190,120);
                    image.Effect = new DropShadowEffect { BlurRadius=14, ShadowDepth=9, Opacity=.2, Color=Colors.SteelBlue };
                    Body.Children.Add(image);
                    Body.Children.Add(Row(Label(Text(fish.Name),20,true)));
                    reason = Join($"{result.Grams} g",Tr(Ranks[fish.Rank]),result.Shiny ? Tr("闪光") : "",
                        session.LastRecord ? Tr("新纪录") : "",$"{Tr("售价")} {result.PriceAtCatch}",$"{Tr("经验")} +{session.LastXp}");
                }
                var details = Label(reason);
                details.TextAlignment = TextAlignment.Center;
                details.Margin = new Thickness(6,8,6,16);
                Body.Children.Add(details);
                var ok = ButtonFor(Tr("收起"),()=>Dismiss(null,null),true);
                ok.MinWidth = 120;
                Body.Children.Add(Row(ok));
                ok.Focus();
                break;
            case "Refusal":
                BeginPanel(key,Tr("鱼饵"),420);
                Body.Children.Add(Label(Format("当前场地和时段，使用【{0}】咬钩率为 0%。",BaitName.Text),16));
                var change = ButtonFor(Tr("更换鱼饵"),()=>{ CancelInput(); ShowPanel("Bait"); },true);
                Body.Children.Add(Row(change,ButtonFor(Tr("仍然抛竿"),()=>
                {
                    HidePanel();
                    if (Step() && confirmation != null) TryCast(true);
                    else CancelInput();
                })));
                change.Focus();
                break;
        }
    }

    void Choices(string key)
    {
        string title = key switch { "Site"=>Tr("钓场"), "Rod"=>Tr("钓竿"), "Bait"=>Tr("鱼饵"), _=>Join(Tr("图鉴"),SiteName.Text) };
        BeginPanel(key,title,key=="Bait" ? 480 : 790);
        if (key == "Book")
        {
            string progress = BuildBookHeader(Journal);
            if (progress.Length > 0) Body.Children.Add(Label(progress,12));
        }
        var grid = new UniformGrid { Columns = key=="Book" ? (ActualWidth < 800 ? 4 : 5) : 3 };
        Body.Children.Add(grid);
        void Option(string name, string path, string info, bool selected, Action apply, RodDef rod = null, bool enabled = true)
        {
            var box = new StackPanel();
            if (path != null) box.Children.Add(Picture(path,key=="Site" ? 168 : 70,key=="Site" ? 110 : 56));
            box.Children.Add(Label(name,16,true));
            if (rod!=null) box.Children.Add(Strip(rod));
            if (info.Length>0) box.Children.Add(Label(info,12));
            var button = ButtonFor(box,()=>
            {
                HidePanel();
                uiNotice = "";
                apply();
                RefreshInfo();
            },selected);
            button.IsEnabled = enabled;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            grid.Children.Add(button);
        }
        if (key == "Site")
        {
            var reasons = BuildSiteLockReasons(Journal);
            foreach (var site in Data.SiteDefs)
            {
                string info = reasons[Data.SiteIndex(site.Id)];
                if (session.SiteUnlocked(site.Id) && !session.SiteModesUnlockedAt(site.Id))
                    info = Join(info, Tr("完成本场景全部剧情后解锁"));
                if (settings.Rod == ContentSnapshot.Bamboo && site.Id != "lake" &&
                    session.RodSelectable(ContentSnapshot.Bamboo))
                    info = Join(info, Tr("需换竿"));
                Option(Text(site.Name),site.Image,info,site.Id==SiteId,
                    ()=>session.SiteId=site.Id, enabled:session.SiteUnlocked(site.Id));
            }
        }
        else if (key == "Rod")
        {
            foreach (var rod in Data.Rods)
            {
                int d = session.RodDurability(rod.Id);
                var owned = session.RodSelectable(rod.Id);
                bool allowed = RodCost.AllowedAtSite(rod.Id, SiteId);
                string detail = owned
                    ? Join(Format("耐久 {0}/{1}",d,rod.MaxDurability),d*5<=rod.MaxDurability ? Tr("耐久预警") : "")
                    : Join(Tr("未拥有"), session.RodUnlocked(rod.Id) ? "" : RodRequirement(rod));
                if (rod.Id == ContentSnapshot.Bamboo)
                    detail = Join(detail, Tr(allowed ? "仅限湖畔使用" : "湖畔专用 · 换竿再用"));
                else if (owned && RodStress.ExtraWear(rod, Data.At(SiteId).OrderByDescending(f => f.Max).FirstOrDefault(),
                    Data.At(SiteId).Max(f => f.Max), Site) > 0)
                    detail = Join(detail, Tr("水急易伤竿"));
                Option(Text(rod.Name),rod.Icon,detail,rod.Id==Rod.Id,()=>settings.Rod=rod.Id,rod,owned && allowed);
            }
        }
        else if (key == "Bait")
        {
            foreach (var bait in Data.Baits)
            {
                if (bait.Infinite && session.Mode != FishingMode.Nightmare) continue;
                string detail = bait.Infinite
                    ? Tr("不限")
                    : Join(Format("余量 {0}",session.BaitUses(bait.Id)),bait.Price>0 ? Format("价格 {0}",bait.Price) : "");
                Option(Text(bait.Name),bait.Icon,detail,
                    bait.Id==settings.Bait,()=>
                    {
                        if (bait.Id == ContentSnapshot.BareHook && !settings.BareHookNoticeSeen)
                            ShowBareHookNotice(true);
                        else settings.Bait = bait.Id;
                    });
            }
        }
        else
        {
            foreach (var fish in Data.At(SiteId))
            {
                var entry = Journal.Codex.FirstOrDefault(c=>c.SpeciesId==fish.SaveId);
                var guide = StoryCatalog.FishGuide(fish.SaveId);
                var box = new StackPanel();
                var card = Card(box);
                card.VerticalAlignment = VerticalAlignment.Top;
                grid.Children.Add(card);
                var img = Picture(fish.Image,102,65);
                if (entry?.Count > 0)
                {
                    box.Children.Add(img);
                    box.Children.Add(Label(Text(fish.Name),15,true));
                    if (StoryCatalog.NativeSpecies(SiteId).Contains(fish.SaveId)) box.Children.Add(Label(Tr("首卷原生"),12));
                    box.Children.Add(Label($"×{entry.Count} · {entry.MaxGrams} g · {Tr("重量纪录")} {(entry.RecordAt ?? entry.FirstCaughtAt):yyyy-MM-dd}",12));
                    box.Children.Add(Label(Tr(guide.Note),12));
                }
                else
                {
                    box.Children.Add(new Border { Height=65, Background=Brushes.Black, Opacity=entry?.Encountered==true ? .4 : .18,
                        OpacityMask = new ImageBrush(img.Source) { Stretch=Stretch.Uniform } });
                    box.Children.Add(Label(Tr("未发现"),14,true));
                    box.Children.Add(Label(Tr(guide.Clue),12));
                    if (entry?.Encountered==true)
                        box.Children.Add(Label(Tr("已遭遇")+" "+new string('★',Math.Max(1,fish.Star)),12));
                }
                if (fish.Builtin && fish.BaitRates.TryGetValue(ContentSnapshot.Bread, out var breadRate) && breadRate <= 0)
                {
                    if (entry?.Count > 0 || entry?.Encountered == true)
                    {
                        var preferred = Data.Baits.FirstOrDefault(b => b.Id == fish.PreferredBait);
                        if (preferred != null)
                            box.Children.Add(Label(Format("面包屑无法引它开口，只对{0}感兴趣。", Text(preferred.Name)),12));
                    }
                    else box.Children.Add(Label(Tr("传闻它对面包屑不屑一顾，或许只肯吃别的饵料。"),12));
                }
                if (entry?.Encountered==true || entry?.Count>0) box.Children.Add(Label(Join(Tr("钓法提示"),Tr(guide.Hint)),12));
            }
            foreach (var missing in Journal.Codex.Where(c=>c.Count>0 && !Data.Fish.Any(f=>f.SaveId==c.SpeciesId)))
                grid.Children.Add(Card(Label($"{Tr("未安装的鱼种")}\n{missing.SpeciesId}\n×{missing.Count} · {missing.MaxGrams} g")));
        }
    }

    Border Strip(RodDef rod) => new()
    {
        Background=Band(BandResolver.Resolve(Scene.From(Site),rod)), Height=6, Width=90, CornerRadius=new CornerRadius(3), Margin=new Thickness(5)
    };

    void Modes()
    {
        BeginPanel("Mode",Tr("钓鱼模式"),550);
        bool modesUnlocked = session.SiteModesUnlocked;
        var custom = new StackPanel { Visibility = ShowIf(session.Mode == FishingMode.Custom) };
        if (!modesUnlocked) Body.Children.Add(Label(Tr("完成本场景全部剧情后解锁"),12));
        foreach (var mode in Enum.GetValues<FishingMode>())
        {
            bool unlocked = mode == FishingMode.Story || modesUnlocked;
            var p = new FishingModeConfig(mode,settings.CustomWaitMin,settings.CustomWaitMax,settings.CustomUnhookBase,
                settings.Weather).Normalized().Profile;
            var option = new StackPanel();
            option.Children.Add(Label($"{Tr(ModeNames[(int)mode]+"模式")}    {p.WaitMin:0}–{p.WaitMax:0}s",16,true));
            string gain = p.CoinMultiplier > 1
                ? $"{Tr("渔币")}/{Tr("经验")} ×{p.CoinMultiplier:0.##}/×{p.XpMultiplier:0.##}" : "";
            string tag = mode switch
            {
                FishingMode.Nightmare => Tr("冲刺/卸力看颜色"),
                FishingMode.Custom => Tr("不计图鉴与剧情"),
                _ => ""
            };
            string auto = p.AllowsAutoFishing
                ? Tr(session.AutoFishingUnlocked ? "可自动" : "允许自动钓鱼（完成三章剧情后解锁）")
                : Tr("禁止自动钓鱼");
            option.Children.Add(Label(Join($"{Tr("脱钩基础值")} {p.UnhookBase:0}", auto, gain, tag),12));
            if (!unlocked) option.Children.Add(Label(Tr("完成本场景全部剧情后解锁"),12));
            var button = ButtonFor(option,()=>
            {
                if (mode == FishingMode.Custom)
                {
                    foreach (var item in Body.Children.OfType<Button>())
                        item.Style = (Style)FindResource(item.Content == option ? "PrimaryButton" : "Tile");
                    custom.Visibility = Visibility.Visible;
                    Scroll.ScrollToEnd();
                    return;
                }
                HidePanel();
                settings.FishingMode = mode;
                NotifySettingsChanged();
            },session.Mode==mode);
            button.IsEnabled = unlocked;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Body.Children.Add(button);
        }
        var min = new TextBox { Text=settings.CustomWaitMin.ToString(), Width=60, MaxLength=3 };
        var max = new TextBox { Text=settings.CustomWaitMax.ToString(), Width=60, MaxLength=3 };
        var risk = new ComboBox { MinWidth=150 };
        foreach (var s in new[] {"0 · 无脱钩（剧情）","8 · 轻度（简单）","16 · 中度（困难）","26 · 极高（噩梦）"})
            risk.Items.Add(Tr(s));
        int[] values = [0,8,16,26];
        risk.SelectedIndex = Array.IndexOf(values,settings.CustomUnhookBase);
        if (risk.SelectedIndex<0) { risk.Items.Add(settings.CustomUnhookBase.ToString()); risk.SelectedIndex=4; }
        custom.Children.Add(Row(Label(Tr("最短候鱼时间（秒）")),min,Label(Tr("最长候鱼时间（秒）")),max));
        custom.Children.Add(Row(Label(Tr("自定义脱钩基础值")),risk));
        string[] weatherNames = ["晴天","多云","小雨","大雨","大雾","特殊天气"];
        int[] weatherValues = [settings.WeatherSunny,settings.WeatherCloudy,settings.WeatherLightRain,
            settings.WeatherHeavyRain,settings.WeatherFog,settings.WeatherSpecial];
        var weatherBoxes = new TextBox[weatherNames.Length];
        var weatherRow = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = 0; i < weatherNames.Length; i++)
        {
            weatherBoxes[i] = new TextBox { Text = weatherValues[i].ToString(), Width = 42, MaxLength = 3 };
            weatherRow.Children.Add(Label(Tr(weatherNames[i])));
            weatherRow.Children.Add(weatherBoxes[i]);
        }
        var weatherPanel = new StackPanel();
        weatherPanel.Children.Add(Row(Label(Tr("天气概率")),Label(Tr("按比例换算"),12)));
        weatherRow.HorizontalAlignment = HorizontalAlignment.Center;
        weatherPanel.Children.Add(weatherRow);
        custom.Children.Add(weatherPanel);
        custom.Children.Add(Label(Tr("不计图鉴与剧情"),12));
        custom.Children.Add(ButtonFor(Tr("应用自定义设置"),()=>
        {
            if (!int.TryParse(min.Text,out int a) || !int.TryParse(max.Text,out int b)) return;
            int WeatherValue(int index) => int.TryParse(weatherBoxes[index].Text, out int v)
                ? Math.Clamp(v, 0, 100) : weatherValues[index];
            var odds = new WeatherOdds(WeatherValue(0),WeatherValue(1),WeatherValue(2),
                WeatherValue(3),WeatherValue(4),WeatherValue(5));
            var cfg = new FishingModeConfig(FishingMode.Custom,a,b,
                risk.SelectedIndex==4 ? settings.CustomUnhookBase : values[risk.SelectedIndex],odds).Normalized();
            HidePanel();
            settings.CustomWaitMin=cfg.CustomWaitMin;
            settings.CustomWaitMax=cfg.CustomWaitMax;
            settings.CustomUnhookBase=cfg.CustomUnhookBase;
            settings.WeatherSunny=cfg.Weather.Sunny;
            settings.WeatherCloudy=cfg.Weather.Cloudy;
            settings.WeatherLightRain=cfg.Weather.LightRain;
            settings.WeatherHeavyRain=cfg.Weather.HeavyRain;
            settings.WeatherFog=cfg.Weather.Fog;
            settings.WeatherSpecial=cfg.Weather.Special;
            settings.FishingMode=cfg.Mode;
            NotifySettingsChanged();
        },true));
        Body.Children.Add(custom);
    }

    void SetupAuto()
    {
        BeginPanel("Auto",Tr("自动钓鱼"),400);
        Body.Children.Add(Label(Join(SiteName.Text,BaitName.Text),16,true));
        if (session.HasReport) Body.Children.Add(Label(Join(Tr("自动钓鱼结束"),Tally)));
        var preview = session.AutoRoundsPreview(Rod.Id,settings.Bait);
        bool owned = Journal.AutoDeviceDurability!=null;
        if (owned) Body.Children.Add(Card(Label(Format("预计 {0}–{1} 轮 · 按实际鱼种磨损结算",preview.Min,preview.Max))));
        Body.Children.Add(Label(Tr("时长（分钟）")));
        string duration=settings.Duration is "0" or "15" or "30" or "60" ? settings.Duration : "30";
        var row=Row();
        foreach (var d in new[] {"15","30","60","0"})
        {
            var radio = new RadioButton { Content=d=="0" ? Tr("不限时") : $"{d} {Tr("分钟")}", Margin=new Thickness(10), IsChecked=duration==d };
            radio.Checked += (_,_)=>duration=d;
            row.Children.Add(radio);
        }
        Body.Children.Add(row);
        var rare = new CheckBox { Content=Tr("稀有渔获提醒"), IsChecked=settings.RareNotice, Margin=new Thickness(6,12,6,12) };
        Body.Children.Add(rare);
        bool available=session.Available && !session.Full && !session.ReadOnly;
        if (!available || settings.KeepAutoOnWindowClose)
            Body.Children.Add(Label(Tr(!owned ? "未获得：完成湖畔第一章后发放。" :
                !session.ModeAllowsAutoFishing ? "当前钓鱼模式不支持自动钓鱼" :
                !session.AutoFishingUnlocked ? "完成三章剧情后解锁自动钓鱼" :
                available ? "关闭钓场后继续" : "无法读取桌宠状态")));
        var begin = ButtonFor(Tr("开始钓鱼"),()=>
        {
            HidePanel();
            settings.Duration=duration;
            settings.RareNotice=rare.IsChecked==true;
            session.Start(settings.Bait,int.Parse(duration),settings.RareNotice,Rod.Id);
        },true);
        begin.IsEnabled=available;
        Body.Children.Add(begin);
    }

    bool bareHookNoticeFromBait;

    void ShowBareHookNotice(bool fromBait)
    {
        bareHookNoticeFromBait = fromBait;
        BeginPanel("BareHookNotice", Tr("空竿直钩"), 460);
        Body.Children.Add(Label(Tr("空竿直钩不消耗鱼饵，仅限噩梦模式。抛竿后会持续等待鱼儿挂钩，等待时间没有上限、全凭运气，期间可随时提前收竿。"), 15));
        Body.Children.Add(Row(
            ButtonFor(Tr("取消"), () =>
            {
                if (bareHookNoticeFromBait) ShowPanel("Bait");
                else
                {
                    settings.Bait = ContentSnapshot.Bread;
                    HidePanel();
                    RefreshInfo();
                }
            }),
            ButtonFor(Tr("确认"), () =>
            {
                settings.BareHookNoticeSeen = true;
                settings.Bait = ContentSnapshot.BareHook;
                HidePanel();
                RefreshInfo();
            }, true)));
    }

    void Confirm(string title, string details, Func<TradeResult> execute, string done, bool income=false)
    {
        if (!CanTrade) return;
        returnTo = panel;
        BeginPanel("Confirm",Tr(title),440);
        Body.Children.Add(Label(details,16));
        Body.Children.Add(Row(ButtonFor(Tr("取消"),()=>ShowPanel(returnTo)),ButtonFor(Tr(title),()=>
        {
            if (panel!="Confirm" || !CanTrade) return;
            var trade = execute();
            uiNotice = trade.Ok ? Tr(done)+(trade.Amount>0 ? (income ? " +" : " -")+trade.Amount : "") : Tr(trade.Error);
            RefreshInfo();
            ShowPanel(returnTo);
        },true)));
    }

    void Bag(bool refresh=false)
    {
        BeginPanel("Bag",Tr("鱼篓"),760,refresh);
        var inventory=Journal.Inventory;
        bool Sellable(FishInstance f) => f.Location==FishLocation.FishBag && f.Origin!=FishOrigin.Legacy;
        var available=inventory.Where(f=>Sellable(f) && !f.Locked).ToDictionary(f=>f.Id);
        selection.IntersectWith(available.Keys);
        int legacyCount = inventory.Count(f => f != null && f.Location == FishLocation.FishBag && f.Origin == FishOrigin.Legacy);
        var tools = Row(Label(Join(BagCount.Text,Journal.BagCount>Journal.Capacity ? Tr("超出容量，仅限制新增") : ""),15,true));
        if (legacyCount > 0)
        {
            var cleanup = ButtonFor(Format("一键清理旧档鱼 ({0})", legacyCount), () =>
            {
                var result = session.ClearLegacyFish();
                uiNotice = result.Ok ? Format("已清理 {0} 条旧档鱼", result.Amount) : Tr(result.Error);
                RefreshInfo();
                Bag(true);
            });
            cleanup.IsEnabled = !session.ReadOnly;
            tools.Children.Add(cleanup);
        }
        foreach (var key in new[] {"按时间","按重量","按鱼种"})
            tools.Children.Add(ButtonFor(Tr(key),()=>{sort=key; Bag();},sort==key));
        Body.Children.Add(tools);
        var guide = BuildSellGuide(Journal);
        if (guide.Length>0) Body.Children.Add(Card(Label(guide)));
        if (uiNotice.Length>0) Body.Children.Add(Label(uiNotice));
        var select = ButtonFor(Tr("默认选择普通重复鱼"),()=>
        {
            selection.Clear();
            foreach (var f in available.Values)
                if (!f.Shiny && !Journal.Codex.Any(c=>c.SpeciesId==f.SpeciesId && c.MaxGrams==f.Grams)) selection.Add(f.Id);
            Bag(true);
        });
        select.IsEnabled = CanTrade;
        var summary=Label("");
        long Total() => selection.Sum(id=>available[id].PriceAtCatch);
        var sell=ButtonFor(Tr("出售所选"),()=>
        {
            var ids = selection.ToArray();
            Confirm("确认出售",Format("将出售 {0} 条，总价 {1} 渔币；受保护 {2} 条。",ids.Length,Total(),inventory.Count(f=>f.Locked)),
                ()=>session.Sell(ids),"出售成功",true);
        },true);
        void Update()
        {
            sell.IsEnabled=CanTrade && selection.Count!=0;
            summary.Text=$"{Tr("出售所选")} {selection.Count} · {Tr("售价")} {Total()}";
        }
        Update();
        Body.Children.Add(Row(summary,select,sell));
        var grid=new UniformGrid { Columns=2 };
        Body.Children.Add(grid);
        var sorted=sort switch
        {
            "按重量"=>inventory.OrderByDescending(f=>f.Grams).ThenByDescending(f=>f.CaughtAt),
            "按鱼种"=>inventory.OrderBy(f=>f.SpeciesId).ThenByDescending(f=>f.Grams),
            _=>inventory.OrderByDescending(f=>f.CaughtAt).ThenByDescending(f=>f.Grams)
        };
        var thumbnails = new Dictionary<string,ImageSource>();
        foreach (var fish in sorted)
        {
            var def=Data.Fish.FirstOrDefault(f=>f.SaveId==fish.SpeciesId);
            var row=new DockPanel();
            var check=new CheckBox { IsEnabled=CanTrade && available.ContainsKey(fish.Id), IsChecked=selection.Contains(fish.Id), VerticalAlignment=VerticalAlignment.Center };
            check.Click+=(_,_)=>{ if (check.IsChecked==true) selection.Add(fish.Id); else selection.Remove(fish.Id); Update(); };
            row.Children.Add(check);
            if (def!=null)
            {
                if (!thumbnails.TryGetValue(def.Image,out var thumbnail))
                    thumbnails[def.Image]=thumbnail=FishingScene.Image(Data,def.Image,108);
                row.Children.Add(new Image { Width=54,Height=54,Source=thumbnail });
            }
            var toggle=ButtonFor(Tr(fish.Locked ? "解锁" : "锁定"),()=>
            {
                if (CanTrade) session.SetLocked(fish.Id,!fish.Locked);
            },true);
            toggle.IsEnabled=CanTrade;
            toggle.Padding=new Thickness(8,5,8,5);
            toggle.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(toggle,Dock.Right);
            row.Children.Add(toggle);
            var meta=new StackPanel();
            meta.Children.Add(Label(def==null ? Join(Tr("未安装的鱼种"),fish.SpeciesId) : Text(def.Name),14,true));
            meta.Children.Add(Label(Join($"{fish.Grams} g",def==null ? "" : Tr(Ranks[def.Rank]),fish.Shiny ? Tr("闪光") : "",
                Tr(fish.Origin switch {FishOrigin.Legacy=>"旧档",FishOrigin.Automatic=>"自动",FishOrigin.Custom=>"自定义",_=>"手动"})),12));
            meta.Children.Add(Label(Sellable(fish) ? $"{Tr("售价")} {fish.PriceAtCatch}" : Tr(fish.Origin==FishOrigin.Legacy ? "旧档不可出售" : "不可出售"),12));
            row.Children.Add(meta);
            grid.Children.Add(Card(row));
        }
    }

    void Shop(bool refresh)
    {
        BeginPanel("Shop",Tr("商店"),690,refresh);
        var level=JournalRules.Level(Journal.Experience);
        Body.Children.Add(Label(Join(Format("当前余额 {0} 渔币",Journal.Coins),$"{Tr("等级")} {level}",
            $"{Tr("经验")} {JournalRules.IntoLevel(Journal.Experience)}/{JournalRules.Need(level)}"),16,true));
        if (uiNotice.Length>0) Body.Children.Add(Label(uiNotice));
        void Item(string name,string icon,string detail,string action,long price,Action click,RodDef rod=null)
        {
            var row=new DockPanel();
            if (icon!=null) row.Children.Add(Picture(icon,44,44));
            var button=ButtonFor(action+(price>0 ? $" ({price})" : ""),click,true);
            button.IsEnabled=click!=null && CanTrade && Journal.Coins>=price;
            button.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(button,Dock.Right);
            row.Children.Add(button);
            if (rod != null)
            {
                var strip=Strip(rod);
                DockPanel.SetDock(strip,Dock.Right);
                row.Children.Add(strip);
            }
            var meta=new StackPanel();
            meta.Children.Add(Label(name,15,true));
            meta.Children.Add(Label(detail,13));
            row.Children.Add(meta);
            Body.Children.Add(Card(row));
        }
        void Repair(string name,int remaining,int max,int fullCost, RodDef rod=null)
        {
            long price=rod!=null ? session.RodRepairQuote(rod)
                : max>0 ? (long)Math.Ceiling(fullCost*(decimal)(max-remaining)/max) : 0;
            var detail=Format("耐久 {0}/{1}",remaining,max);
            if (rod != null)
            {
                long unit = RodCost.Repair(rod, 1);
                detail = Join(detail, unit > 0 ? Format("每耐久 {0}", unit) : Tr("免费修"));
            }
            var warning=remaining*5<=max ? Tr(rod==null ? "装置耐久预警" : "钓竿耐久预警") : "";
            Item(name,rod?.Icon,Join(detail,warning),Tr(remaining>=max ? "耐久已满" : "修理"),price,remaining>=max ? null :
                ()=>Confirm("确认修理",Join(name,detail+" → "+max,Format("价格 {0}",price)),
                    ()=>rod==null ? session.RepairDevice() : session.RepairRod(rod.Id),"修理完成"),rod);
        }
        Body.Children.Add(Label(Tr("渔币兑换桌宠币"), 17, true));
        long exchangeCapCoins = session.HostExchangeDailyCapCoins;
        long exchangedCoinsToday = session.ExchangedCoinsToday;
        long exchangeRateCents = session.HostExchangeRateCentsPerCoin;
        var exchangeCard = new Grid();
        exchangeCard.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        exchangeCard.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var exchangeInfo = new StackPanel();
        exchangeInfo.Children.Add(Label(Format("当前兑换倍率：1 渔币 = {0} 桌宠币 · 单向兑换",
            OrderMoney(exchangeRateCents)), 13, true));
        exchangeInfo.Children.Add(Label(Format("今日额度：{0}/{1} 渔币", exchangedCoinsToday, exchangeCapCoins), 12));
        if (session.HostLinkBlocked)
            exchangeInfo.Children.Add(Label(Tr("宿主存档无法核对，桌宠币兑换已停用，本次渔币已退还。"), 12));
        else if (!settings.HostMoneyLinkEnabled)
            exchangeInfo.Children.Add(Label(Tr("请先在设置中开启本体金钱联动"), 12));
        exchangeCard.Children.Add(exchangeInfo);
        long maxExchangeCoins = Math.Max(0, Math.Min(Journal.Coins, exchangeCapCoins - exchangedCoinsToday));
        var exchangeInput = new TextBox
        {
            Width = 54, MaxLength = 10, Text = maxExchangeCoins.ToString(),
            BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Foreground = (Brush)FindResource("PrimaryText"), FontSize = 16,
            FontWeight = FontWeights.SemiBold, HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0),
            CaretBrush = (Brush)FindResource("DARKPrimary"), FocusVisualStyle = null
        };
        var exchangeInputBorder = new Border
        {
            Child = exchangeInput, Background = Brushes.White,
            BorderBrush = (Brush)FindResource("DARKPrimary"), BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 4, 8, 4),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0)
        };
        var exchangeButton = ButtonFor(Tr("兑换"), () =>
        {
            if (!CanTrade) return;
            if (!long.TryParse(exchangeInput.Text.Trim(), out long amount) || amount <= 0)
            {
                uiNotice = Tr("请输入大于 0 的整数渔币数量");
            }
            else
            {
                var result = session.ExchangeHostMoney(amount, settings.HostMoneyLinkEnabled);
                uiNotice = result.Ok
                    ? Format("已兑换：消耗 {0} 渔币，获得 {1} 桌宠币", result.CoinsSpent, OrderMoney(result.HostMoneyCents))
                    : Tr(result.Error);
            }
            RefreshInfo();
            Shop(true);
        }, true);
        exchangeButton.IsEnabled = CanTrade;
        var exchangeActions = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 0, 0, 0)
        };
        exchangeActions.Children.Add(Label(Tr("消耗渔币"), 13));
        exchangeActions.Children.Add(exchangeInputBorder);
        exchangeActions.Children.Add(exchangeButton);
        Grid.SetColumn(exchangeActions, 1);
        exchangeCard.Children.Add(exchangeActions);
        Body.Children.Add(Card(exchangeCard));
        Body.Children.Add(Label(Tr("钓竿"),17,true));
        foreach (var rod in Data.Rods)
        {
            string name=Text(rod.Name);
            if (session.RodSelectable(rod.Id)) Repair(name,session.RodDurability(rod.Id),rod.MaxDurability,rod.RepairPrice,rod);
            else
            {
                long price=session.RodPrice(rod);
                bool unlocked=session.RodUnlocked(rod.Id);
                string detail=Join(Tr("未拥有"),Tr("耐久")+" "+rod.MaxDurability);
                if (!unlocked) detail=Join(detail,RodRequirement(rod));
                Item(name,rod.Icon,detail,Tr(unlocked ? "购买" : "未解锁"),unlocked ? price : 0,
                    unlocked ? ()=>Confirm("确认购买",Join(name,Format("价格 {0}",price),Tr("耐久")+" "+rod.MaxDurability),
                        ()=>session.BuyRod(rod.Id),"购买成功") : null,rod);
            }
        }
        Body.Children.Add(Label(Tr("鱼饵"),17,true));
        foreach (var bait in Data.Baits)
        {
            if (bait.Infinite) continue;
            string name=Text(bait.Name);
            int uses=session.BaitUses(bait.Id);
            string detail=Join(Format("余量 {0}",uses),Format("每份 {0} 次",bait.UsesPerPortion));
            string added=Format("新增 {0} 次",bait.UsesPerPortion);
            if (bait.FreeRefill)
            {
                int threshold = ContentSnapshot.FreeRefillThreshold(bait.Id);
                detail = Join(detail, Format("低于 {0} 份可领取", threshold));
                bool available = uses < threshold;
                Item(name, bait.Icon, detail, Tr(available ? "免费领取" : "量足暂不可领"), 0, available ?
                    ()=>Confirm("确认领取",Join(name,Format("补至 {0} 次", bait.UsesPerPortion)),()=>session.ClaimFreeBait(bait.Id),"领取成功",true) : null);
            }
            else Item(name,bait.Icon,detail,Tr("购买"),bait.Price,
                ()=>Confirm("确认购买",Join(name,Format("价格 {0}",bait.Price),added,Format("购买后余量 {0} 次",uses+bait.UsesPerPortion)),
                    ()=>session.BuyBait(bait.Id),"购买成功"));
        }
        Body.Children.Add(Label(Tr("自动钓鱼装置"),17,true));
        if (Journal.AutoDeviceDurability is int durability)
            Repair(Tr("自动钓鱼装置"),durability,ContentSnapshot.AutoDeviceMax,ContentSnapshot.AutoDeviceRepair);
        else Body.Children.Add(Label(Tr("未获得：完成湖畔第一章后发放。")));
    }

    string RodRequirement(RodDef rod)
    {
        var parts = new List<string>();
        if (JournalRules.Level(Journal.Experience) < rod.UnlockLevel)
            parts.Add(string.Format(Tr("需要 Lv.{0}"), rod.UnlockLevel));
        if (!string.IsNullOrEmpty(rod.RequiresChapter) &&
            !(Journal.Story?.CompletedChapters?.Contains(rod.RequiresChapter) ?? false))
        {
            var chapter = StoryCatalog.Chapter(rod.RequiresChapter);
            parts.Add(Tr("还需完成前置章节") + (chapter != null ? " · " + Tr(chapter.Title) : ""));
        }
        return string.Join(" · ", parts);
    }

    string[] BuildSiteLockReasons(Journal journal)
    {
        var completed = journal.Story?.CompletedChapters ?? [];
        int level = JournalRules.Level(journal.Experience);
        return Data.SiteDefs.Select(s =>
        {
            if (session.SiteUnlocked(s.Id)) return "";
            var parts = new List<string>();
            if (level < s.UnlockLevel) parts.Add(string.Format(Tr("需要 Lv.{0}"), s.UnlockLevel));
            if (!string.IsNullOrEmpty(s.RequiresChapter) && !completed.Contains(s.RequiresChapter))
            {
                var chapter = StoryCatalog.Chapter(s.RequiresChapter);
                parts.Add(Tr("还需完成前置章节") + (chapter != null ? " · " + Tr(chapter.Title) : ""));
            }
            if (parts.Count == 0) parts.Add(Tr("还需完成前置章节"));
            return string.Join(" · ", parts);
        }).ToArray();
    }

    string BuildSellGuide(Journal journal) => StoryEngine.SellGuideMode(journal, Data) switch
    {
        1 => Tr("首次出售优先选中未保护的重复湖鱼；出售不会减少图鉴记录。"),
        2 => Tr("图鉴记录不会因出售减少。当前湖鱼都处于保护状态，你可以再钓一条重复鱼，或主动解除一条保护后再出售。"),
        _ => ""
    };

    string BuildBookHeader(Journal journal)
    {
        var codex = journal.Codex.ToDictionary(c => c.SpeciesId);
        var native = StoryCatalog.NativeSpecies(SiteId);
        if (native.Length == 0) return "";
        int found = native.Count(id => codex.TryGetValue(id, out var entry) && entry.Count > 0);
        int done = journal.Story?.CompletedChapters?.Count(id => StoryCatalog.Chapters.Any(ch => ch.Id == id)) ?? 0;
        return Format("原生 {0}/{1} · 章节 {2}/{3}", found, native.Length, done, StoryCatalog.Chapters.Length);
    }

    string orderDetailId = "", orderSelectionFor = "";
    readonly HashSet<Guid> orderSelection = [];

    static string OrderMoney(long cents) => (cents / 100.0).ToString("0.##");

    string OrderRequirement(DailyOrder order)
    {
        if (!string.IsNullOrEmpty(order.DefinitionId) && Data.OrderDefAt(order.DefinitionId) is { } external)
            return Text(external.Requirement);
        var species = Data.Fish.FirstOrDefault(f => f.SaveId == order.SpeciesId);
        string speciesName = species != null ? Text(species.Name) : order.SpeciesId;
        var site = Data.SiteAt(order.SiteId);
        string siteName = site != null ? Text(site.Name) : order.SiteId;
        return order.Kind switch
        {
            OrderKind.Species => Format("提交 {0} 条{1}", order.Count, speciesName),
            OrderKind.Site => Format("提交 {0} 条{1}渔获", order.Count, siteName),
            OrderKind.Quality => Format("提交 {0} 条{2}{1}及以上渔获", order.Count,
                Tr(Ranks[Math.Clamp(order.MinRank, 0, Ranks.Length - 1)]), siteName),
            _ => ""
        };
    }

    string OrderRewardLine(DailyOrder order)
    {
        var parts = new List<string>();
        if (order.RewardCoins > 0) parts.Add($"{order.RewardCoins} {Tr("渔币")}");
        if (order.RewardXp > 0) parts.Add($"{Tr("经验")} +{order.RewardXp}");
        if (order.RewardBaitUses > 0 && !string.IsNullOrEmpty(order.RewardBaitId))
        {
            var bait = Data.Baits.FirstOrDefault(b => b.Id == order.RewardBaitId);
            parts.Add((bait != null ? Text(bait.Name) : order.RewardBaitId) + $" ×{order.RewardBaitUses}");
        }
        return Join(parts.ToArray());
    }

    string OrderStatusText(DailyOrder order) =>
        Tr(order.Submitted ? "已完成" : order.Accepted ? "已接取" : "可接取");

    string OrderErrorText(string error, DailyOrder order) =>
        error == "需要提交 {0} 条符合条件的鱼" ? Format(error, order?.Count ?? 0) : Tr(error);

    string OriginName(FishOrigin origin) => Tr(origin switch
    {
        FishOrigin.Legacy => "旧档", FishOrigin.Automatic => "自动", FishOrigin.Custom => "自定义", _ => "手动"
    });

    void Orders(bool refresh = false)
    {
        if (!session.ReadOnly) session.RefreshOrders();
        BeginPanel("Order", Tr("每日委托"), 720, refresh);
        var state = session.Orders;
        Body.Children.Add(Label(string.IsNullOrEmpty(state.Day) ? Tr("每日委托") :
            Format("今日委托 · {0}", state.Day), 17, true));
        Body.Children.Add(Label(Tr("委托当日有效，次日刷新。"), 12));
        if (session.OrdersClockRollback)
            Body.Children.Add(Label(Tr("系统日期早于委托日期，已保持当前委托。"), 12));
        if (uiNotice.Length > 0) Body.Children.Add(Label(uiNotice));
        foreach (var order in state.Orders.OrderBy(o => o.Slot))
        {
            var box = new Grid();
            box.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            box.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var info = new StackPanel();
            info.Children.Add(Label(Join(OrderRequirement(order), OrderStatusText(order)), 15, true));
            info.Children.Add(Label(Join(Tr("委托奖励"), OrderRewardLine(order)), 12));
            box.Children.Add(info);
            var actions = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 0, 0, 0)
            };
            if (!order.Submitted && !order.Accepted)
            {
                var accept = ButtonFor(Tr("接取"), () =>
                {
                    if (!CanTrade) return;
                    var result = session.AcceptOrder(order.Id);
                    uiNotice = result.Ok ? Tr("已接取委托") : Tr(result.Error);
                    RefreshInfo();
                    Orders(true);
                }, true);
                accept.IsEnabled = CanTrade;
                actions.Children.Add(accept);
            }
            if (!order.Submitted && order.Accepted)
            {
                var submit = ButtonFor(Tr("提交渔获"), () =>
                {
                    if (!CanTrade) return;
                    orderDetailId = order.Id;
                    orderSelectionFor = "";
                    uiNotice = "";
                    ShowPanel("OrderSubmit");
                }, true);
                submit.IsEnabled = CanTrade;
                actions.Children.Add(submit);
            }
            if (actions.Children.Count > 0)
            {
                Grid.SetColumn(actions, 1);
                box.Children.Add(actions);
            }
            Body.Children.Add(Card(box));
        }
        if (state.Orders.Count > 0 && state.Orders.All(o => o.Submitted))
            Body.Children.Add(Label(Tr("已提交全部今日委托。"), 13, true));
        Body.Children.Add(Label(Tr("委托集章"), 17, true));
        var stamps = new UniformGrid { Columns = 3 };
        foreach (var stamp in OrderCatalog.Stamps)
        {
            bool earned = state.Stamps.Contains(stamp.Id);
            var box = new StackPanel();
            box.Children.Add(Label(Tr(stamp.Name), 14, true));
            box.Children.Add(Label(Tr(stamp.Description), 12));
            box.Children.Add(Label(Tr(earned ? "已获得" : "未获得"), 12));
            stamps.Children.Add(Card(box));
        }
        Body.Children.Add(stamps);
    }

    void OrderDetail(bool refresh = false)
    {
        var state = session.Orders;
        var order = state?.Orders?.FirstOrDefault(o => o.Id == orderDetailId);
        if (order == null || order.Submitted || !order.Accepted)
        {
            orderDetailId = "";
            orderSelection.Clear();
            orderSelectionFor = "";
            Orders(refresh);
            return;
        }
        BeginPanel("OrderSubmit", Tr("选择要提交的鱼"), 720, refresh);
        Body.Children.Add(Label(OrderRequirement(order), 16, true));
        Body.Children.Add(Label(Join(Tr("委托奖励"), OrderRewardLine(order)), 12));
        Body.Children.Add(Label(Tr("默认仅选中未保护的鱼。"), 12));
        if (uiNotice.Length > 0) Body.Children.Add(Label(uiNotice));
        var eligible = OrderEngine.EligibleFish(Journal, order, Data);
        var eligibleIds = eligible.Select(f => f.Id).ToHashSet();
        if (orderSelectionFor != order.Id)
        {
            orderSelectionFor = order.Id;
            orderSelection.Clear();
            foreach (var fish in eligible.Where(f => !f.Locked).Take(order.Count))
                orderSelection.Add(fish.Id);
        }
        orderSelection.IntersectWith(eligibleIds);
        Body.Children.Add(Label(Tr("可提交的鱼"), 14, true));
        if (eligible.Count == 0) Body.Children.Add(Label(Tr("没有符合条件的鱼。")));
        var countLabel = Label("", 13, true);
        TextBlock lockWarning = Label("", 12, true);
        var submit = ButtonFor(Tr("确认提交"), () => SubmitOrderNow(order), true);
        void UpdateSelection()
        {
            countLabel.Text = Format("已选 {0}/{1} 条", orderSelection.Count, order.Count);
            int lockedCount = eligible.Count(f => f.Locked && orderSelection.Contains(f.Id));
            lockWarning.Text = lockedCount > 0 ? Format("包含 {0} 条保护鱼，确定一并提交？", lockedCount) : "";
            lockWarning.Visibility = ShowIf(lockWarning.Text.Length > 0);
            submit.IsEnabled = CanTrade && orderSelection.Count == order.Count;
        }
        var grid = new UniformGrid { Columns = 2 };
        foreach (var fish in eligible)
        {
            var def = Data.Fish.FirstOrDefault(f => f.SaveId == fish.SpeciesId);
            var row = new DockPanel();
            var check = new CheckBox
            {
                IsEnabled = CanTrade,
                IsChecked = orderSelection.Contains(fish.Id),
                VerticalAlignment = VerticalAlignment.Center
            };
            check.Click += (_, _) =>
            {
                if (check.IsChecked == true) orderSelection.Add(fish.Id);
                else orderSelection.Remove(fish.Id);
                UpdateSelection();
            };
            row.Children.Add(check);
            if (def != null) row.Children.Add(Picture(def.Image, 42, 42));
            var meta = new StackPanel();
            meta.Children.Add(Label(def == null ? fish.SpeciesId : Text(def.Name), 13, true));
            meta.Children.Add(Label(Join($"{fish.Grams} g", OriginName(fish.Origin), fish.Locked ? Tr("锁定") : ""), 12));
            row.Children.Add(meta);
            grid.Children.Add(Card(row));
        }
        Body.Children.Add(grid);
        Body.Children.Add(Row(countLabel, submit));
        Body.Children.Add(lockWarning);
        Body.Children.Add(Label(Tr("提交后将从鱼篓移除所选鱼，图鉴记录不会减少。"), 12));
        UpdateSelection();
    }

    void SubmitOrderNow(DailyOrder order)
    {
        if (!CanTrade || order == null) return;
        var ids = orderSelection.ToArray();
        if (ids.Length != order.Count) return;
        var result = session.SubmitOrder(order.Id, ids);
        if (!result.Ok)
        {
            uiNotice = OrderErrorText(result.Error, order);
            RefreshInfo();
            OrderDetail(true);
            return;
        }
        var parts = new List<string> { Tr("委托完成") };
        if (result.Coins > 0) parts.Add($"{result.Coins} {Tr("渔币")}");
        if (result.Xp > 0) parts.Add($"{Tr("经验")} +{result.Xp}");
        if (result.BaitUses > 0 && !string.IsNullOrEmpty(result.BaitId))
        {
            var bait = Data.Baits.FirstOrDefault(b => b.Id == result.BaitId);
            parts.Add((bait != null ? Text(bait.Name) : result.BaitId) + $" ×{result.BaitUses}");
        }
        foreach (string stamp in result.Stamps ?? [])
        {
            var def = OrderCatalog.Stamp(stamp);
            if (def != null) parts.Add(Format("获得集章：{0}", Tr(def.Name)));
        }
        uiNotice = Join(parts.ToArray());
        orderDetailId = "";
        orderSelection.Clear();
        orderSelectionFor = "";
        RefreshInfo();
        ShowPanel("Order");
    }
}
