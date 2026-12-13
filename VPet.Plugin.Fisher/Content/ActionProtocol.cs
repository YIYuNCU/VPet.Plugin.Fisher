using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace VPet.Plugin.Fisher;

internal record ActionFrame(string Resource, int Ms, double FeetX, double FeetY, double TipX, double TipY);
internal record ActionClip(string Key, ImmutableArray<ActionFrame> Frames, string DesktopGraph)
{
    public bool Loop => Key is "ready" or "wait" or "reel";
    public bool HoldLast => Key == "charge";
}
internal record ActionEvent(Guid Session, string PetId, string Action, ActionClip Clip);

internal sealed class ActionProtocol
{
    // 0.3.2 has no installed desktop player. Only an explicit host-side registration can allow a graph.
    readonly Func<string,string,bool> registered;
    public ActionProtocol(Func<string,string,bool> registered = null) => this.registered = registered ?? ((_,_)=>false);
    public event Action<ActionEvent> Changed;
    public ActionEvent Current { get; private set; }
    string binding;
    Guid session;
    public static AnimationDef Select(IEnumerable<AnimationDef> all, string pet, string preferred)
    {
        var choices=all.Where(a=>a.PetId==pet).ToArray();
        return choices.Length==1 ? choices[0] : choices.FirstOrDefault(a=>a.Id==preferred);
    }

    public ActionClip Resolve(AnimationDef selected, string pet, string key, AnimationDef builtin = null)
    {
        if (selected?.PetId!=pet) selected=null;
        if (builtin?.PetId!=pet || pet!="vup") builtin=null;
        var source=selected;
        if (source==null || !source.Actions.TryGetProperty(key,out _))
        {
            if (builtin!=null && builtin.Actions.TryGetProperty(key,out _)) source=builtin;
            else { source ??= builtin; key="wait"; }
        }
        if (source==null || !source.Actions.TryGetProperty(key,out var clip)) return null;
        var frames=ImmutableArray.CreateBuilder<ActionFrame>();
        foreach(var frame in clip.GetProperty("frames").EnumerateArray())
        {
            var feet=frame.GetProperty("feet");
            var tip=frame.GetProperty("tip");
            frames.Add(new(source.Resources[frame.GetProperty("image").GetString()],(int)frame.GetProperty("ms").GetDecimal(),
                feet[0].GetDouble(),feet[1].GetDouble(),tip[0].GetDouble(),tip[1].GetDouble()));
        }
        string graph=clip.TryGetProperty("desktopGraph",out var g) ? g.GetString() : null;
        return new(key,frames.ToImmutable(),graph!=null && registered(pet,graph) ? graph : null);
    }

    public void Emit(ContentSnapshot data, string pet, string preferred, string key)
    {
        var token=$"{data.Version}/{pet}/{preferred}";
        if (binding!=token) { Cancel(); binding=token; session=Guid.NewGuid(); }
        if (Current?.Action==key) return;
        var source=Select(data.Animations,pet,preferred);
        Current=new(session,pet,key,Resolve(source,pet,key));
        Changed?.Invoke(Current);
    }
    public bool IsCurrent(ActionEvent message) => message!=null && ReferenceEquals(Current,message);
    public void Cancel() { binding=null; Current=null; session=Guid.Empty; }
}
