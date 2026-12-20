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
        public bool RareNotice
        {
            get => !Contains("RareNotice") || GetBool("RareNotice");
            set => SetBool("RareNotice", value);
        }
        bool DefaultTrue(string key) => !Contains(key) || GetBool(key);
        public bool ShowChargePercent { get => DefaultTrue("ShowChargePercent"); set => SetBool("ShowChargePercent", value); }
        public bool ChargeColorHint { get => DefaultTrue("ChargeColorHint"); set => SetBool("ChargeColorHint", value); }
        public bool ShowOperationHints { get => DefaultTrue("ShowOperationHints"); set => SetBool("ShowOperationHints", value); }
        public bool ShowPredictionRing { get => GetBool("ShowPredictionRing"); set => SetBool("ShowPredictionRing", value); }
        public bool KeepAutoOnWindowClose { get => DefaultTrue("KeepAutoOnWindowClose"); set => SetBool("KeepAutoOnWindowClose", value); }
        public bool ReduceMotion { get => GetBool("ReduceMotion"); set => SetBool("ReduceMotion", value); }
        public bool HighContrastHints { get => GetBool("HighContrastHints"); set => SetBool("HighContrastHints", value); }
        public string DisabledPacks { get => GetString("DisabledPacks", ""); set => SetString("DisabledPacks",value); }
        public string PreferredAction(string pet) => GetString(ActionKey(pet), "");
        public void PreferAction(string pet,string id) => SetString(ActionKey(pet),id);
        static string ActionKey(string pet) => "Pet_" + System.Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(pet));

        public bool TestFixture
        {
            get => GetString("TestFixture", "0") == "1";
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
