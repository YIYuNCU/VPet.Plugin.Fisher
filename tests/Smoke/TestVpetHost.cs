using System;
using System.Collections.Generic;
using System.Windows.Controls;

// Minimal host interface stubs so multiplayer protocol/room code can be linked into Smoke without the
// VPet runtime. FakeIMPWindows in MultiplayerTests drives these as a deterministic in-memory P2P network.
namespace VPet_Simulator.Windows.Interface;

public struct MPMessage
{
    public int Type { get; set; }
    public ulong To { get; set; }
    private string content;
    public void SetContent(string value) => content = value;
    public string GetContent() => content ?? "";
}

public interface IMPFriend
{
    ulong FriendID { get; }
    string Name { get; }
    ulong LobbyID { get; }
    bool IsMe { get; }
}

public interface IMPWindows
{
    ulong LobbyID { get; }
    IEnumerable<IMPFriend> Friends { get; }
    ulong HostID { get; }
    bool IsHost { get; }
    bool IsGameRunning { get; set; }
    TabControl TabControl { get; }
    bool Joinable { get; set; }
    event Action<ulong> OnMemberLeave;
    event Action<ulong> OnMemberJoined;
    event Action<ulong, MPMessage> ReceivedMessage;
    event Action ClosingMutiPlayer;
    bool SendMessage(ulong to, MPMessage message);
    bool SendMessageALL(MPMessage message);
    void Log(string message);
}
