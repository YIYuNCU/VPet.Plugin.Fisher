using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace VPet.Plugin.Fisher.PackTool;

internal static class Theme
{
    public const string Bg = "#06131C";
    public const string Panel = "#0D222F";
    public const string Panel2 = "#102C3C";
    public const string Panel3 = "#15384B";
    public const string Line = "#214658";
    public const string LineSoft = "#183646";
    public const string Text = "#EAF6F9";
    public const string Muted = "#8DAFBC";
    public const string Faint = "#648796";
    public const string Accent = "#3AD8C5";
    public const string AccentStrong = "#19B8A6";
    public const string AccentInk = "#04231F";
    public const string Gold = "#FFC86B";
    public const string Danger = "#FF6B7B";
    public const string Warn = "#FFD166";
    public const string Ok = "#5BE39A";

    public static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private static ResourceDictionary resources;

    private static bool initialized;

    public static void Init(Application app)
    {
        if (initialized) return;
        initialized = true;
        const string xaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
  <SolidColorBrush x:Key=""FptTextBrush"" Color=""#EAF6F9""/>
  <SolidColorBrush x:Key=""FptMutedBrush"" Color=""#8DAFBC""/>
  <SolidColorBrush x:Key=""FptFaintBrush"" Color=""#648796""/>
  <SolidColorBrush x:Key=""FptLineBrush"" Color=""#214658""/>
  <SolidColorBrush x:Key=""FptLineSoftBrush"" Color=""#183646""/>
  <SolidColorBrush x:Key=""FptAccentBrush"" Color=""#3AD8C5""/>
  <SolidColorBrush x:Key=""FptGoldBrush"" Color=""#FFC86B""/>
  <SolidColorBrush x:Key=""FptDangerBrush"" Color=""#FF6B7B""/>
  <SolidColorBrush x:Key=""FptWarnBrush"" Color=""#FFD166""/>
  <SolidColorBrush x:Key=""FptOkBrush"" Color=""#5BE39A""/>

  <Style x:Key=""FptBtnBase"" TargetType=""Button"">
    <Setter Property=""Background"" Value=""#123244""/>
    <Setter Property=""Foreground"" Value=""{StaticResource FptTextBrush}""/>
    <Setter Property=""BorderBrush"" Value=""{StaticResource FptLineBrush}""/>
    <Setter Property=""BorderThickness"" Value=""1""/>
    <Setter Property=""Padding"" Value=""13,7""/>
    <Setter Property=""FontSize"" Value=""13""/>
    <Setter Property=""FontWeight"" Value=""SemiBold""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""SnapsToDevicePixels"" Value=""True""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Button"">
          <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""10"" Padding=""{TemplateBinding Padding}"">
            <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsMouseOver"" Value=""True"">
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""#4EDFD0""/>
              <Setter TargetName=""bd"" Property=""Background"" Value=""#194256""/>
            </Trigger>
            <Trigger Property=""IsPressed"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Opacity"" Value=""0.82""/>
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False"">
              <Setter TargetName=""bd"" Property=""Opacity"" Value=""0.42""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""FptPrimaryBtn"" TargetType=""Button"" BasedOn=""{StaticResource FptBtnBase}"">
    <Setter Property=""Background"" Value=""#2BD1BE""/>
    <Setter Property=""Foreground"" Value=""#04231F""/>
    <Setter Property=""BorderBrush"" Value=""#61F2DF""/>
  </Style>
  <Style x:Key=""FptGoldBtn"" TargetType=""Button"" BasedOn=""{StaticResource FptBtnBase}"">
    <Setter Property=""Background"" Value=""#F3B551""/>
    <Setter Property=""Foreground"" Value=""#3A2400""/>
    <Setter Property=""BorderBrush"" Value=""#FFE0A6""/>
  </Style>
  <Style x:Key=""FptDangerBtn"" TargetType=""Button"" BasedOn=""{StaticResource FptBtnBase}"">
    <Setter Property=""Background"" Value=""#3B1820""/>
    <Setter Property=""Foreground"" Value=""#FF8E9B""/>
    <Setter Property=""BorderBrush"" Value=""#6E3040""/>
  </Style>
  <Style x:Key=""FptSmallBtn"" TargetType=""Button"" BasedOn=""{StaticResource FptBtnBase}"">
    <Setter Property=""Padding"" Value=""9,4""/>
    <Setter Property=""FontSize"" Value=""12""/>
    <Setter Property=""FontWeight"" Value=""Normal""/>
  </Style>
  <Style x:Key=""FptLinkBtn"" TargetType=""Button"" BasedOn=""{StaticResource FptBtnBase}"">
    <Setter Property=""Background"" Value=""Transparent""/>
    <Setter Property=""BorderBrush"" Value=""Transparent""/>
    <Setter Property=""Padding"" Value=""8,5""/>
    <Setter Property=""Foreground"" Value=""#8DAFBC""/>
  </Style>

  <Style x:Key=""FptInputStyle"" TargetType=""TextBox"">
    <Setter Property=""Background"" Value=""#061823""/>
    <Setter Property=""Foreground"" Value=""{StaticResource FptTextBrush}""/>
    <Setter Property=""BorderBrush"" Value=""{StaticResource FptLineBrush}""/>
    <Setter Property=""BorderThickness"" Value=""1""/>
    <Setter Property=""Padding"" Value=""10,8""/>
    <Setter Property=""FontSize"" Value=""13""/>
    <Setter Property=""CaretBrush"" Value=""{StaticResource FptAccentBrush}""/>
    <Setter Property=""SelectionBrush"" Value=""#2C6C74""/>
    <Setter Property=""MinHeight"" Value=""36""/>
    <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""TextBox"">
          <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""8"">
            <ScrollViewer x:Name=""PART_ContentHost"" Margin=""{TemplateBinding Padding}"" VerticalAlignment=""{TemplateBinding VerticalContentAlignment}""/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsKeyboardFocused"" Value=""True"">
              <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""#3AD8C5""/>
            </Trigger>
            <Trigger Property=""IsEnabled"" Value=""False"">
              <Setter TargetName=""bd"" Property=""Opacity"" Value=""0.5""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""FptComboItemStyle"" TargetType=""ComboBoxItem"">
    <Setter Property=""Foreground"" Value=""{StaticResource FptTextBrush}""/>
    <Setter Property=""Padding"" Value=""10,7""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ComboBoxItem"">
          <Border x:Name=""bd"" Background=""Transparent"" CornerRadius=""6"" Padding=""{TemplateBinding Padding}"">
            <ContentPresenter Content=""{TemplateBinding Content}"" ContentTemplate=""{TemplateBinding ContentTemplate}"" ContentTemplateSelector=""{TemplateBinding ContentTemplateSelector}"" ContentStringFormat=""{TemplateBinding ContentStringFormat}"" VerticalAlignment=""Center""/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsHighlighted"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""#173C4F""/>
            </Trigger>
            <Trigger Property=""IsSelected"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""#1B4A5C""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""FptComboStyle"" TargetType=""ComboBox"">
    <Setter Property=""Foreground"" Value=""{StaticResource FptTextBrush}""/>
    <Setter Property=""Background"" Value=""#061823""/>
    <Setter Property=""BorderBrush"" Value=""{StaticResource FptLineBrush}""/>
    <Setter Property=""FontSize"" Value=""13""/>
    <Setter Property=""MinHeight"" Value=""36""/>
    <Setter Property=""ItemContainerStyle"" Value=""{StaticResource FptComboItemStyle}""/>
    <Setter Property=""MaxDropDownHeight"" Value=""320""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ComboBox"">
          <Grid>
            <ToggleButton x:Name=""ToggleButton"" Focusable=""False"" ClickMode=""Press""
                          IsChecked=""{Binding Path=IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"">
              <ToggleButton.Template>
                <ControlTemplate TargetType=""ToggleButton"">
                  <Border x:Name=""bd"" Background=""#061823"" BorderBrush=""{StaticResource FptLineBrush}"" BorderThickness=""1"" CornerRadius=""8"">
                    <TextBlock Text=""▾"" Foreground=""{StaticResource FptMutedBrush}"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,0,12,0""/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property=""IsMouseOver"" Value=""True"">
                      <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""#3AD8C5""/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <ContentPresenter IsHitTestVisible=""False"" Content=""{TemplateBinding SelectionBoxItem}"" ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}"" ContentTemplateSelector=""{TemplateBinding ItemTemplateSelector}"" ContentStringFormat=""{TemplateBinding SelectionBoxItemStringFormat}"" Margin=""10,0,30,0"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
            <Popup x:Name=""Popup"" Placement=""Bottom"" IsOpen=""{TemplateBinding IsDropDownOpen}"" AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Slide"">
              <Border Background=""#0D2534"" BorderBrush=""{StaticResource FptLineBrush}"" BorderThickness=""1"" CornerRadius=""8"" MinWidth=""{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}"" MaxHeight=""{TemplateBinding MaxDropDownHeight}"" Margin=""0,4,0,0"" Padding=""4"">
                <ScrollViewer VerticalScrollBarVisibility=""Auto"">
                  <ItemsPresenter/>
                </ScrollViewer>
              </Border>
            </Popup>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key=""FptCheckStyle"" TargetType=""CheckBox"">
    <Setter Property=""Foreground"" Value=""{StaticResource FptTextBrush}""/>
    <Setter Property=""FontSize"" Value=""13""/>
    <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
  </Style>
</ResourceDictionary>";
        resources = (ResourceDictionary)XamlReader.Parse(xaml);
        app.Resources.MergedDictionaries.Add(resources);
    }

    public static Style Get(string key)
    {
        if (!key.StartsWith("Fpt", StringComparison.Ordinal)) key = "Fpt" + key;
        return (Style)Application.Current.FindResource(key);
    }
    public static Brush B(string hex) => Brush(hex);

    public static Button Button(string text, string style = "FptBtnBase", string glyph = null)
    {
        var b = new Button { Style = Get(style) };
        if (glyph == null)
        {
            b.Content = text;
        }
        else
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12,
                Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center
            });
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            b.Content = sp;
        }
        return b;
    }

    public static TextBlock Label(string text, bool muted = false, double size = 13, bool bold = false)
    {
        return new TextBlock
        {
            Text = text, FontSize = size,
            Foreground = B(muted ? Muted : Text),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap
        };
    }

    public static Border Card(UIElement child, Thickness? padding = null, string background = null, string border = null)
    {
        return new Border
        {
            Background = B(background ?? "#0D222F"),
            BorderBrush = B(border ?? Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = padding ?? new Thickness(18),
            Child = child
        };
    }

    public static Border Pill(string text, string colorHex = Accent, string bgHex = "#12303D")
    {
        return new Border
        {
            Background = B(bgHex), BorderBrush = B(colorHex), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 5, 5),
            Child = new TextBlock { Text = text, Foreground = B(colorHex), FontSize = 11.5 }
        };
    }
}
