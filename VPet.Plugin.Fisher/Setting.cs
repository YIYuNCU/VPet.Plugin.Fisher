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
        public string DisabledPacks { get => GetString("DisabledPacks", ""); set => SetString("DisabledPacks",value); }

        public bool Enabled
        {
            get => GetBool("Enabled");
            set => SetBool("Enabled", value);
        }
    }
}
