using LinePutScript;

namespace VPet.Plugin.Fisher
{
    /// <summary>设置类：继承 Line，宿主负责持久化。</summary>
    public class Setting : Line
    {
        public Setting() : base("Fisher", "") { }

        public Setting(ILine line) : base(line) { }

        public bool Enabled
        {
            get => GetBool("Enabled");
            set => SetBool("Enabled", value);
        }
    }
}
