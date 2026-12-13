using System;
using System.IO;
using System.Linq;
using VPet.Plugin.Fisher;

internal static class SessionTests
{
    sealed class Fixed : Random
    {
        public int Draws;
        public override double NextDouble() { Draws++; return .5; }
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue,int maxValue) => minValue;
    }

    static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Extension(ContentStore store)
    {
        double time=0;
        var pet=new PetStatus(new object(),"");
        var s=new FishingSession(store,()=>pet,new Fixed(),()=>time);
        int notices=0;
        s.RareCaught+=_=>notices++;
        const string bait="example.river:mayfly";
        s.Start(bait,30,true);
        Require(s.Pause==PauseReason.Refused && s.Attempts==0,"All refused");
        s.Stop();
        s.Site=1;
        s.Start(bait,0,true);
        for(int i=1;i<=608;i++)
        {
            time=i;
            s.Pulse();
            Require(s.Caught==i/8 && notices==(i<8 ? 0 : i<608 ? 1 : 2),"Rare cooldown or bite rate");
        }
        Require(s.Rare==76 && s.Remaining==null && s.Journal.Catches.All(c=>c.SpeciesId=="example.river:amber_dace"),"Extension");
        s.Stop();
        Console.WriteLine("PASS all-refused, unlimited, external fish, 8s bites, 600s rare cooldown");
    }

    public static void Run()
    {
        double now=0;
        var store=new ContentStore();
        PetStatus pet=null;
        var rng=new Fixed();
        var s=new FishingSession(store,()=>pet,rng,()=>now);
        void Advance(int seconds) { for(int i=0;i<seconds;i++) { now++; s.Pulse(); } }
        void Start(int minutes=15) => s.Start(ContentSnapshot.Bread,minutes,false);
        Start();
        Require(!s.Running && !s.Available,"Unavailable host");
        pet=new(new object(),"",Energy:.25);
        Start(1);
        Require(!s.Running,"Duration validation");
        Start();
        int draws=rng.Draws;
        Start(60);
        Advance(7);
        Require(s.Attempts==0 && s.Remaining==893,"Duplicate start");
        Require(s.AttemptDuration==8 && s.AttemptElapsed==7 && s.LastCatchImage==null,"Automatic timing");
        now+=7200;
        s.Pulse();
        Require(s.AttemptElapsed==0,"Reset cast after time jump");
        Advance(7);
        Require(s.Attempts==0 && s.Remaining==886,"No offline catch-up");
        pet=pet with { Energy=.24 };
        Advance(1);
        pet=pet with { Energy=.39 };
        Advance(30);
        Require(s.Pause==PauseReason.Tired && s.Remaining==886,"Energy hysteresis");
        pet=pet with { Energy=.40 };
        Advance(30);
        Advance(7);
        Require(s.Pause==PauseReason.None && s.Attempts==0 && rng.Draws==draws,"Pause re-rolled");
        foreach(var reason in new[]{PauseReason.Sleeping,PauseReason.Travel,PauseReason.Busy,PauseReason.Ill})
        {
            pet=pet with {Activity=reason,Energy=null};
            Advance(1);
            Require(s.Pause==reason && s.Attempts==0,"Activity before commit");
            pet=pet with {Activity=PauseReason.None};
            Advance(30);
            Advance(7);
        }
        s.PauseByUser();
        Advance(60);
        Require(s.Pause==PauseReason.User && rng.Draws==draws,"Manual pause");
        s.Resume();
        Advance(7);
        pet=pet with {Save=new object()};
        Advance(61);
        Require(s.Pause==PauseReason.Switched && s.Attempts==0,"Save switch");
        s.Resume();
        Advance(8);
        Require(s.Caught==1 && s.Attempts==1,"Confirm new save");
        var last=s.Journal.Catches.Last();
        Require(s.AttemptElapsed==0 && s.LastCatchImage==$"Fish/{last.SpeciesId}.png","Committed catch image");
        Require(ModStorage.Append(last).Catches.Count==s.Journal.Catches.Count,"Duplicate round");
        s.Stop();
        Advance(30);
        Require(!s.Running && s.Caught==1,"Stop");
        Require(s.AttemptDuration==0 && s.LastCatchImage==null,"Stopped animation");
        Start();
        Advance(900);
        Require(!s.Running && s.Remaining==0 && s.Caught==112,"Session expiry");
        string path=Path.Combine(VPet_Simulator.Windows.Interface.ExtensionValue.GetMODStorage("Fisher"),"journal.json");
        var before=File.ReadAllBytes(path);
        Start();
        using (File.Open(path+".tmp",FileMode.Create,FileAccess.Write,FileShare.None)) Advance(8);
        Advance(60);
        Require(s.Pause==PauseReason.Save && s.Unsaved && s.Caught==0 && File.ReadAllBytes(path).SequenceEqual(before),"Write rollback");
        Require(s.AttemptDuration==0 && s.LastCatchImage==null,"No landing on save error");
        s.Resume();
        Advance(8);
        Require(!s.Unsaved && s.Caught==1,"Confirmed retry");
        s.Stop();
        Console.WriteLine("PASS session duration, pause, activity, hysteresis, suspend, switching, deduplication and write recovery");
    }
}
