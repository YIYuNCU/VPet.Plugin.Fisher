using LinePutScript;

namespace VPet.Plugin.Fisher
{
    /// <summary>设置类：继承 Line，宿主负责持久化。</summary>
    public class Setting : Line
    {
        public Setting() : base("Fisher", "") { }

        public Setting(ILine line) : base(line) { }

        public string Rod { get => GetString("Rod", ContentSnapshot.Bamboo); set => SetString("Rod",value); }
        public string Bait { get => GetString("Bait", ContentSnapshot.Bread); set => SetString("Bait",value); }
        public string Duration { get => GetString("Duration", "30"); set => SetString("Duration",value); }
        public bool RareNotice { get => GetBool("RareNotice"); set => SetBool("RareNotice",value); }
        public string DisabledPacks { get => GetString("DisabledPacks", ""); set => SetString("DisabledPacks",value); }
        public string PreferredAction(string pet) => GetString(ActionKey(pet), "");
        public void PreferAction(string pet,string id) => SetString(ActionKey(pet),id);
        static string ActionKey(string pet) => "Pet_" + System.Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(pet));

        public bool TestFixture
        {
            get => GetString("TestFixture", "1") != "0";
            set => SetString("TestFixture", value ? "1" : "0");
        }

        public bool Enabled
        {
            get => GetBool("Enabled");
            set => SetBool("Enabled", value);
        }

        // Code extensions are read-only by default; writes require explicit plugin configuration.
        public bool AllowExtensionWrites
        {
            get => GetBool("AllowExtensionWrites");
            set => SetBool("AllowExtensionWrites", value);
        }
    }
}
