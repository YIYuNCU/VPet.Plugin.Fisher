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
        public bool BareHookNoticeSeen { get => GetBool("BareHookNoticeSeen"); set => SetBool("BareHookNoticeSeen", value); }
        public string FishingModeName
        {
            get => FishingModeConfig.ParseMode(GetString("FishingMode", "Story")).ToString();
            set => SetString("FishingMode", FishingModeConfig.ParseMode(value).ToString());
        }
        public FishingMode FishingMode
        {
            get => FishingModeConfig.ParseMode(GetString("FishingMode", "Story"));
            set => SetString("FishingMode", value.ToString());
        }
        public int CustomWaitMin
        {
            get => System.Math.Clamp(GetInt("CustomWaitMin", 8), FishingModeConfig.MinAllowedWait, FishingModeConfig.MaxAllowedWait);
            set => SetInt("CustomWaitMin", System.Math.Clamp(value, FishingModeConfig.MinAllowedWait, FishingModeConfig.MaxAllowedWait));
        }
        public int CustomWaitMax
        {
            get => System.Math.Clamp(GetInt("CustomWaitMax", 20), FishingModeConfig.MinAllowedWait, FishingModeConfig.MaxAllowedWait);
            set => SetInt("CustomWaitMax", System.Math.Clamp(value, FishingModeConfig.MinAllowedWait, FishingModeConfig.MaxAllowedWait));
        }
        public int CustomUnhookBase
        {
            get => System.Math.Clamp(GetInt("CustomUnhookBase", 8), FishingModeConfig.MinAllowedUnhookBase, FishingModeConfig.MaxAllowedUnhookBase);
            set => SetInt("CustomUnhookBase", System.Math.Clamp(value, FishingModeConfig.MinAllowedUnhookBase, FishingModeConfig.MaxAllowedUnhookBase));
        }
        public int WeatherSunny { get => System.Math.Clamp(GetInt("WeatherSunny", 35), 0, 100); set => SetInt("WeatherSunny", System.Math.Clamp(value, 0, 100)); }
        public int WeatherCloudy { get => System.Math.Clamp(GetInt("WeatherCloudy", 25), 0, 100); set => SetInt("WeatherCloudy", System.Math.Clamp(value, 0, 100)); }
        public int WeatherLightRain { get => System.Math.Clamp(GetInt("WeatherLightRain", 20), 0, 100); set => SetInt("WeatherLightRain", System.Math.Clamp(value, 0, 100)); }
        public int WeatherHeavyRain { get => System.Math.Clamp(GetInt("WeatherHeavyRain", 10), 0, 100); set => SetInt("WeatherHeavyRain", System.Math.Clamp(value, 0, 100)); }
        public int WeatherFog { get => System.Math.Clamp(GetInt("WeatherFog", 7), 0, 100); set => SetInt("WeatherFog", System.Math.Clamp(value, 0, 100)); }
        public int WeatherSpecial { get => System.Math.Clamp(GetInt("WeatherSpecial", 3), 0, 100); set => SetInt("WeatherSpecial", System.Math.Clamp(value, 0, 100)); }
        internal WeatherOdds Weather => new(WeatherSunny, WeatherCloudy, WeatherLightRain, WeatherHeavyRain, WeatherFog, WeatherSpecial);
        public bool SoundEnabled { get => DefaultTrue("SoundEnabled"); set => SetBool("SoundEnabled", value); }
        public int SoundVolume
        {
            get => System.Math.Clamp(Contains("SoundVolume") ? GetInt("SoundVolume", 70) : 70, 0, 100);
            set => SetInt("SoundVolume", System.Math.Clamp(value, 0, 100));
        }
        public bool BackgroundMusicEnabled { get => DefaultTrue("BackgroundMusicEnabled"); set => SetBool("BackgroundMusicEnabled", value); }
        public int BackgroundMusicVolume
        {
            get => System.Math.Clamp(Contains("BackgroundMusicVolume") ? GetInt("BackgroundMusicVolume", 35) : 35, 0, 100);
            set => SetInt("BackgroundMusicVolume", System.Math.Clamp(value, 0, 100));
        }
        internal FishingModeConfig ModeConfig() => new FishingModeConfig(FishingMode, CustomWaitMin, CustomWaitMax, CustomUnhookBase, Weather).Normalized();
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

        // Optional host money linkage is off by default; orders still pay fisher coins and items.
        public bool HostMoneyLinkEnabled
        {
            get => GetBool("HostMoneyLinkEnabled");
            set => SetBool("HostMoneyLinkEnabled", value);
        }
    }
}
