using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace VPet.Plugin.Fisher;

public partial class FishingWindow
{
    void Diary(bool refresh)
    {
        BeginPanel("Diary",Tr("远游渔记"),740,refresh);
        int level = JournalRules.Level(Journal.Experience, Data);
        Body.Children.Add(Label(Join(Tr(StoryCatalog.VolumeTitle),$"{Tr("等级")} {level}",Tr("章节进度")+" "+DiaryCount.Text),17,true));
        foreach (var chapter in StoryCatalog.Chapters)
        {
            if (!StoryEngine.ChapterUnlocked(Journal,chapter,Data))
            {
                Body.Children.Add(Card(Label(Tr("未解锁"))));
                continue;
            }
            bool done=StoryEngine.ChapterCompleted(Journal,chapter.Id);
            var box=new StackPanel();
            box.Children.Add(Label(Join(Tr(chapter.Title),Tr(done ? "已完成" : "当前章节")),16,true));
            box.Children.Add(Label(Join(SiteNameOf(chapter.SiteId),Tr(chapter.Npc))));
            box.Children.Add(Label(Join(Tr("传闻"),Tr(chapter.Clue))));
            if (done) box.Children.Add(Label(Join(Tr("回顾"),Tr(chapter.Review))));
            box.Children.Add(Label(Tr("章节目标"),14,true));
            foreach (var item in chapter.Objectives)
            {
                bool met=StoryEngine.ObjectiveDone(Journal,item);
                int count=StoryEngine.ObjectiveProgress(Journal,item);
                var line=Label($"{(met ? "✓" : "○")}  {Tr(item.Text)}  {(item.ManualOnly ? "✎" : "")}  {count}/{item.Count}  {Tr(met ? "已完成" : "未完成")}");
                if (met && !settings.HighContrastHints) line.Foreground=Brushes.SeaGreen;
                box.Children.Add(line);
            }
            box.Children.Add(Label(Join(Tr("获得奖励"),Join(RewardLines(chapter.Reward))),14,true));
            var card=Card(box);
            card.BorderBrush=done ? Brushes.SeaGreen : (Brush)FindResource("DARKPrimary");
            card.BorderThickness=new Thickness(3,0,0,0);
            Body.Children.Add(card);
        }
        if (StoryEngine.EpilogueUnlocked(Journal,Data) || StoryEngine.EpilogueCompleted(Journal))
        {
            Body.Children.Add(Label(Join(Tr(StoryCatalog.EpilogueTitle),Tr(StoryEngine.EpilogueCompleted(Journal) ? "已完成" : "未完成")),16,true));
            foreach (string line in StoryCatalog.EpilogueLines) Body.Children.Add(Label(Tr(line)));
        }
        else Body.Children.Add(Card(Label(Join(Tr("未解锁"),Tr("暂无记录")))));
        if (StoryEngine.AfterwordCompleted(Journal))
        {
            Body.Children.Add(Label(Join(Tr(StoryCatalog.AfterwordTitle),Tr("已完成")),16,true));
            foreach (string line in StoryCatalog.AfterwordLines) Body.Children.Add(Label(Tr(line)));
        }
        var seen = Journal.Story?.SeenEvents ?? new HashSet<string>();
        var replay = new List<(string Id, string Label)>();
        if (seen.Contains(StoryCatalog.PrologueEvent))
            replay.Add((StoryCatalog.PrologueEvent, Tr(StoryCatalog.PrologueTitle)));
        foreach (var chapter in StoryCatalog.Chapters)
        {
            if (seen.Contains(chapter.IntroEventId))
                replay.Add((chapter.IntroEventId, Join(Tr(chapter.Title), Tr("开场"))));
            if (seen.Contains(chapter.CompleteEventId))
                replay.Add((chapter.CompleteEventId, Join(Tr(chapter.Title), Tr("结语"))));
        }
        if (seen.Contains(StoryCatalog.EpilogueEvent))
            replay.Add((StoryCatalog.EpilogueEvent, Tr(StoryCatalog.EpilogueTitle)));
        if (seen.Contains(StoryCatalog.AfterwordEvent))
            replay.Add((StoryCatalog.AfterwordEvent, Tr(StoryCatalog.AfterwordTitle)));
        if (seen.Contains(StoryCatalog.MultiplayerIntroEvent))
            replay.Add((StoryCatalog.MultiplayerIntroEvent, Tr(StoryCatalog.MultiplayerIntroTitle)));
        foreach (var item in StoryCatalog.Collectibles)
        {
            if (!seen.Contains(item.Id)) continue;
            string kind = Tr(item.Kind switch { "keepsake"=>"信物", "postcard"=>"明信片", _=>"称号" });
            replay.Add((item.Id, Join(Tr(item.Name), kind)));
        }
        if (replay.Count > 0)
        {
            Body.Children.Add(Label(Tr("复看剧情"),17,true));
            var list = new WrapPanel();
            foreach (var (id, label) in replay)
            {
                var button = ButtonFor(label, () => ReplayStory(id));
                button.Margin = new Thickness(4);
                list.Children.Add(button);
            }
            Body.Children.Add(list);
        }
        Body.Children.Add(Label(Tr("旅途收集"),17,true));
        var items=new UniformGrid { Columns=3 };
        Body.Children.Add(items);
        foreach (var item in StoryCatalog.Collectibles)
        {
            if (!Journal.Story.Collectibles.Contains(item.Id))
            {
                items.Children.Add(Card(Label(Tr("未获得"))));
                continue;
            }
            string kind=Tr(item.Kind switch { "keepsake"=>"信物","postcard"=>"明信片","collectible"=>"收集品",_=>"称号" });
            var box=new StackPanel();
            box.Children.Add(Label(Join(Tr(item.Name),kind),14,true));
            box.Children.Add(Label(Tr(item.Description),13));
            box.Children.Add(Label(Tr("已获得"),12));
            items.Children.Add(Card(box));
        }
        Body.Children.Add(Label(Tr("终局收集"),17,true));
        Body.Children.Add(Label(Format("首卷原生鱼 {0}/30 · 三鱼王 {1}/3",
            StoryEngine.NativeDiscoveredCount(Journal),StoryEngine.GuardianRecordedCount(Journal)),14));
        Body.Children.Add(Label(Tr("三鱼王拓印"),15,true));
        var guardians=new UniformGrid { Columns=3 };
        foreach (var speciesId in StoryCatalog.GuardianIds)
        {
            if (!StoryEngine.SpeciesDiscovered(Journal,speciesId))
            {
                var locked=new StackPanel();
                locked.Children.Add(Label(Tr("未记录"),14,true));
                guardians.Children.Add(Card(locked));
                continue;
            }
            var box=new StackPanel();
            var image=Picture(StoryCatalog.GuardianRubbing(speciesId),210,140);
            if (image.Source!=null) box.Children.Add(image);
            var fish=Data.Fish.FirstOrDefault(f=>f.SaveId==speciesId);
            box.Children.Add(Label(Join(fish!=null ? Text(fish.Name) : speciesId,Tr("鱼王")),14,true));
            box.Children.Add(Label(Join(SiteNameOf(StoryCatalog.GuardianSite(speciesId)),Tr("已记录")),12));
            guardians.Children.Add(Card(box));
        }
        Body.Children.Add(guardians);
        Body.Children.Add(Label(Tr("在对应钓场钓获或于图鉴记录鱼王后，拓印插画便会点亮。"),12));
        Body.Children.Add(Label(Tr("终局奖励"),15,true));
        var endgameReward=StoryCatalog.Collectible(StoryCatalog.TitleVolumeComplete);
        if (endgameReward!=null && Journal.Story.Collectibles.Contains(endgameReward.Id))
        {
            var box=new StackPanel();
            box.Children.Add(Label(Join(Tr(endgameReward.Name),Tr("称号")),14,true));
            box.Children.Add(Label(Tr(endgameReward.Description),13));
            box.Children.Add(Label(Tr("已获得"),12));
            Body.Children.Add(Card(box));
        }
        else
        {
            Body.Children.Add(Card(Label(Tr("集齐首卷 30 种原生鱼并完成隐藏尾声「旧船票的背面」后获得。"))));
        }
    }

    string SiteNameOf(string siteId)
    {
        var site = Data.SiteAt(siteId);
        return site != null ? Text(site.Name) : "";
    }

    string[] RewardLines(StoryRewardDef reward)
    {
        var list = new List<string>();
        if (reward == null) return [];
        if (reward.AutoDevice) list.Add(Tr("自动钓鱼装置（三章后启用）"));
        if (reward.BagCapacity > 0) list.Add(Format("鱼篓容量提升至 {0}", reward.BagCapacity));
        if (reward.Id == "reward:vol1.ch1.complete")
        {
            list.Add(Tr("湖畔之外水势更急，先备好轻木竿。"));
            list.Add(Tr("青竹竿只适合湖畔，去新水岸前记得换竿。"));
        }
        else if (reward.Id == "reward:vol1.ch2.complete")
            list.Add(Tr("海岸鱼势更急，留意钓竿耐久与修理费。"));
        if (reward.Coins > 0) list.Add(reward.Coins + " " + Tr("渔币"));
        if (!string.IsNullOrEmpty(reward.BaitId) && reward.BaitUses > 0)
        {
            var bait = Data.Baits.FirstOrDefault(b => b.Id == reward.BaitId);
            list.Add((bait != null ? Text(bait.Name) : reward.BaitId) + " ×" + reward.BaitUses);
        }
        if (!string.IsNullOrEmpty(reward.CollectibleId))
        {
            var item = StoryCatalog.Collectible(reward.CollectibleId);
            if (item != null) list.Add(Tr(item.Name));
        }
        if (!string.IsNullOrEmpty(reward.TitleId) && reward.TitleId != reward.CollectibleId)
        {
            var item = StoryCatalog.Collectible(reward.TitleId);
            if (item != null) list.Add(Tr(item.Name));
        }
        return list.ToArray();
    }

    static string[] StoryFrames(string id) => id switch
    {
        StoryCatalog.PrologueEvent => ["Story/prologue/prologue_0.png", "Story/prologue/prologue_1.png"],
        StoryCatalog.Ch1Id + ".intro" => ["Story/ch1/ch1_intro.png"],
        StoryCatalog.Ch1Id + ".complete" => ["Story/ch1/ch1_complete.png"],
        StoryCatalog.Ch2Id + ".intro" => ["Story/ch2/ch2_intro.png"],
        StoryCatalog.Ch2Id + ".complete" => ["Story/ch2/ch2_complete.png"],
        StoryCatalog.Ch3Id + ".intro" => ["Story/ch3/ch3_intro.png"],
        StoryCatalog.Ch3Id + ".complete" => ["Story/ch3/ch3_complete.png"],
        StoryCatalog.EpilogueEvent => ["Story/epilogue/epilogue_0.png", "Story/epilogue/epilogue_1.png"],
        StoryCatalog.AfterwordEvent => ["Story/afterword/afterword_0.png"],
        StoryCatalog.MultiplayerIntroEvent => ["Story/multiplayer/multiplayer_intro.png"],
        "keepsake:lake_bottle" => ["Story/keepsake/keepsake_lake.png"],
        "keepsake:creek_diary" => ["Story/keepsake/keepsake_creek.png"],
        "keepsake:coast_key" => ["Story/keepsake/keepsake_coast.png"],
        _ => []
    };


    string storyId;
    bool replayingStory;

    void ReplayStory(string id)
    {
        if (panel != "Diary" || string.IsNullOrWhiteSpace(id)) return;
        if (Journal.Story?.SeenEvents?.Contains(id) != true) return;
        ShowStory(id, true);
    }

    void EndStory(bool skipped)
    {
        bool replay = replayingStory;
        replayingStory = false;
        HidePanel();
        if (replay)
        {
            ShowPanel("Diary");
            return;
        }
        if (session.MarkStoryEventSeen(storyId,skipped)) TryStory();
        else RefreshInfo();
    }

    void TryStory()
    {
        if (panel != null || held || round.State!=Phase.Ready || confirmation!=null || session.ReadOnly) return;
        var id = session.NextStoryEvent();
        if (string.IsNullOrEmpty(id) || id==storyId) return;
        ShowStory(id, false);
    }

    void ShowStory(string id, bool replay)
    {
        storyId=id;
        replayingStory=replay;
        string title = "", npc = "";
        string anim = "card";
        var lines = new List<string>();
        var rewards = new List<string>();
        if (id == StoryCatalog.PrologueEvent)
        {
            title = Tr(StoryCatalog.PrologueTitle);
            anim = "prologue";
            lines.AddRange(StoryCatalog.PrologueLines.Select(Tr));
        }
        else if (id == StoryCatalog.EpilogueEvent)
        {
            title = Tr(StoryCatalog.EpilogueTitle);
            anim = "epilogue";
            lines.AddRange(StoryCatalog.EpilogueLines.Select(Tr));
            var titleItem = StoryCatalog.Collectible(StoryCatalog.TitleMessenger);
            if (titleItem != null) rewards.Add(Tr(titleItem.Name));
        }
        else if (id == StoryCatalog.AfterwordEvent)
        {
            title = Tr(StoryCatalog.AfterwordTitle);
            anim = "afterword";
            lines.AddRange(StoryCatalog.AfterwordLines.Select(Tr));
        }
        else if (id == StoryCatalog.MultiplayerIntroEvent)
        {
            title = Tr(StoryCatalog.MultiplayerIntroTitle);
            npc = Tr("小岚");
            anim = "multiplayer";
            lines.AddRange(StoryCatalog.MultiplayerIntroLines.Select(Tr));
        }
        else if (id.EndsWith(".intro", StringComparison.Ordinal) || id.EndsWith(".complete", StringComparison.Ordinal))
        {
            bool complete = id.EndsWith(".complete", StringComparison.Ordinal);
            var chapterId = id[..id.LastIndexOf('.')];
            var chapter = StoryCatalog.Chapter(chapterId);
            if (chapter != null)
            {
                title = Tr(chapter.Title);
                npc = Tr(chapter.Npc);
                anim = chapter.Id switch
                {
                    StoryCatalog.Ch1Id => "ch1",
                    StoryCatalog.Ch2Id => "ch2",
                    StoryCatalog.Ch3Id => "ch3",
                    _ => "chapter"
                };
                lines.AddRange((complete ? chapter.CompleteLines : chapter.IntroLines).Select(Tr));
                if (complete) rewards.AddRange(RewardLines(chapter.Reward));
            }
        }
        else
        {
            var item = StoryCatalog.Collectible(id);
            if (item != null)
            {
                title = Tr(item.Name);
                anim = item.Kind;
                lines.Add(Tr(item.Description));
                if (item.Kind == "keepsake")
                {
                    var diary = StoryCatalog.KeepsakeDiary(id);
                    if (!string.IsNullOrEmpty(diary)) lines.Add(Tr(diary));
                }
                rewards.Add(Tr(item.Name));
            }
        }
        if (title.Length == 0 && lines.Count == 0) title = Tr("旅途收集");

        BeginPanel("Story",title,620);
        var colors = anim switch
        {
            "prologue" => ("#F6ECD8","#E3D3B5"), "ch1" => ("#FFE9F0","#CDEFFF"),
            "ch2" => ("#FFF0DD","#F6CFA6"), "ch3" => ("#D7F2FF","#A7D8EF"),
            "epilogue" => ("#FFF4C9","#E7BD7A"), "afterword" => ("#F3ECFF","#FFD9A8"),
            "multiplayer" => ("#E8F7F1","#CDE9FF"),
            _ => ("#E9F7FF","#FFF4D9")
        };
        var stage=new Grid { Height=190, ClipToBounds=true };
        var backdrop = new Border { Child=stage, CornerRadius=new CornerRadius(12), Margin=new Thickness(4),
            Background=new LinearGradientBrush((Color)ColorConverter.ConvertFromString(colors.Item1),(Color)ColorConverter.ConvertFromString(colors.Item2),70) };
        Body.Children.Add(backdrop);
        if (settings.HighContrastHints) backdrop.Background=Brushes.Black;
        else
        {
            // Keep the animated margins behind the illustration and the missing-art card.
            var decoration = new System.Windows.Shapes.Path { Stretch=Stretch.Fill, Opacity=.62, Margin=new Thickness(12,14,12,14) };
            if (anim is "multiplayer")
            {
                decoration.Fill=Brushes.LightCyan;
                decoration.Data=Geometry.Parse("M8 34 Q12 22 24 26 Q25 39 8 34 Z M72 116 Q62 104 51 108 Q52 122 72 116 Z M104 4 Q118 4 114 17 Q99 17 104 4 Z M470 136 Q479 125 488 137 Q485 147 470 136 Z");
            }
            else if (anim is "ch1" or "ch2" or "prologue")
            {
                decoration.Fill = anim=="ch2" ? Brushes.Chocolate : Brushes.LightPink;
                decoration.Data = Geometry.Parse("M10 38 Q11 26 24 28 Q23 40 10 38 Z M70 118 Q60 103 49 108 Q50 122 70 118 Z M98 0 Q113 1 109 14 Q94 14 98 0 Z M463 142 Q472 131 481 143 Q478 153 463 142 Z M510 55 Q502 43 491 48 Q491 63 510 55 Z M546 103 Q532 103 537 91 Q546 89 546 103 Z");
            }
            else if (anim=="ch3")
            {
                decoration.Fill=Brushes.LightYellow;
                decoration.Data=Geometry.Parse("M540 82 L0 0 L0 165 Z");
            }
            else
            {
                decoration.Fill=new RadialGradientBrush(Colors.White,Colors.Transparent);
                decoration.Data=new EllipseGeometry(new Point(0,0),1,1);
            }
            stage.Children.Add(decoration);
            if (!settings.ReduceMotion)
            {
                var shift = new TranslateTransform();
                decoration.RenderTransform=shift;
                shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-9,9,TimeSpan.FromSeconds(3))
                    { AutoReverse=true, RepeatBehavior=RepeatBehavior.Forever, EasingFunction=new SineEase { EasingMode=EasingMode.EaseInOut } });
                decoration.Unloaded += (_,_) => shift.BeginAnimation(TranslateTransform.YProperty,null);
            }
        }
        int count=0;
        foreach (var frame in StoryFrames(id))
        {
            var image=Picture(frame,300,190);
            if (image.Source==null) continue;
            stage.Children.Add(image);
            count++;
            if (settings.ReduceMotion) break;
            image.Opacity=0;
            image.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromSeconds(.55))
                { BeginTime=TimeSpan.FromSeconds((count-1)*.4) });
        }
        if (count==0)
        {
            var card=Card(Label("✦  "+Join(npc,title),19,true));
            card.HorizontalAlignment=HorizontalAlignment.Center;
            card.VerticalAlignment=VerticalAlignment.Center;
            stage.Children.Add(card);
        }
        int index=0;
        var dialogue=Label(lines.FirstOrDefault() ?? "",16);
        dialogue.Margin=new Thickness(10,16,10,12);
        Body.Children.Add(dialogue);
        if (!replay && rewards.Count>0) Body.Children.Add(Card(Label(Join(Tr("获得奖励"),Join(rewards.ToArray())),14,true)));
        Button previous=null, next=null;
        void ShowLine()
        {
            dialogue.Text = lines.Count == 0 ? "" : lines[Math.Clamp(index, 0, lines.Count - 1)];
            if (previous != null) previous.IsEnabled = index > 0;
        }
        previous=ButtonFor(Tr("上一幕"),()=>
        {
            if (index <= 0) return;
            index--;
            ShowLine();
        });
        next=ButtonFor(Tr("继续"),()=>
        {
            if (++index<lines.Count) ShowLine();
            else EndStory(false);
        },true);
        ShowLine();
        Body.Children.Add(Row(previous,ButtonFor(Tr("跳过对话"),()=>EndStory(true)),next));
        next.Focus();
    }
}
