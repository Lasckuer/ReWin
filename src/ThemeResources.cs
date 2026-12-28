using System.Windows;
using System.Windows.Markup;

namespace ReWin
{
    public static class ThemeResources
    {
        public static ResourceDictionary Load()
        {
            return (ResourceDictionary)XamlReader.Parse(Xaml);
        }

        private const string Xaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">

    <!-- Minimalist Obsidian / Linear-inspired Palette -->
    <SolidColorBrush x:Key=""BgCanvas"" Color=""#0B0D12""/>
    <SolidColorBrush x:Key=""BgSurface"" Color=""#11151E""/>
    <SolidColorBrush x:Key=""BgCard"" Color=""#141925""/>
    <SolidColorBrush x:Key=""BgHover"" Color=""#1A2130""/>
    <SolidColorBrush x:Key=""BgInput"" Color=""#0E121A""/>
    <SolidColorBrush x:Key=""BorderLine"" Color=""#1F2736""/>
    <SolidColorBrush x:Key=""BorderStrong"" Color=""#2F3B52""/>

    <SolidColorBrush x:Key=""TextPrimary"" Color=""#F3F6FB""/>
    <SolidColorBrush x:Key=""TextSecondary"" Color=""#94A3B8""/>
    <SolidColorBrush x:Key=""TextMuted"" Color=""#5C6B84""/>

    <SolidColorBrush x:Key=""Accent"" Color=""#5B8DEF""/>
    <SolidColorBrush x:Key=""AccentHover"" Color=""#73A0F8""/>
    <SolidColorBrush x:Key=""AccentSoft"" Color=""#16233B""/>
    <SolidColorBrush x:Key=""Green"" Color=""#34D399""/>
    <SolidColorBrush x:Key=""GreenSoft"" Color=""#102822""/>
    <SolidColorBrush x:Key=""Amber"" Color=""#FBBF24""/>
    <SolidColorBrush x:Key=""AmberSoft"" Color=""#2A2110""/>
    <SolidColorBrush x:Key=""Red"" Color=""#F87171""/>
    <SolidColorBrush x:Key=""RedSoft"" Color=""#2E1619""/>

    <!-- Primary CTA Button -->
    <Style x:Key=""PrimaryBtn"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{StaticResource Accent}""/>
        <Setter Property=""Foreground"" Value=""White""/>
        <Setter Property=""FontSize"" Value=""13.5""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""Padding"" Value=""22,10""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""b"" Background=""{TemplateBinding Background}"" CornerRadius=""9"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""b"" Property=""Background"" Value=""{StaticResource AccentHover}""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter TargetName=""b"" Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Danger Button -->
    <Style x:Key=""DangerBtn"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""#DC2626""/>
        <Setter Property=""Foreground"" Value=""White""/>
        <Setter Property=""FontSize"" Value=""13.5""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""Padding"" Value=""18,10""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""b"" Background=""{TemplateBinding Background}"" CornerRadius=""9"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""b"" Property=""Background"" Value=""#EF4444""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Subtle Outline Button -->
    <Style x:Key=""SubtleBtn"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{StaticResource BgCard}""/>
        <Setter Property=""Foreground"" Value=""{StaticResource TextPrimary}""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Padding"" Value=""13,7""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""BorderBrush"" Value=""{StaticResource BorderLine}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""b"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""{TemplateBinding BorderThickness}""
                            CornerRadius=""8"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""b"" Property=""Background"" Value=""{StaticResource BgHover}""/>
                            <Setter TargetName=""b"" Property=""BorderBrush"" Value=""{StaticResource BorderStrong}""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter TargetName=""b"" Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Segmented Nav Pill -->
    <Style x:Key=""SegmentBtn"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""{StaticResource TextSecondary}""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""FontWeight"" Value=""Medium""/>
        <Setter Property=""Padding"" Value=""18,7""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""b"" Background=""{TemplateBinding Background}"" CornerRadius=""7"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""b"" Property=""Opacity"" Value=""0.9""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Clean Minimal CheckBox -->
    <Style TargetType=""CheckBox"">
        <Setter Property=""Foreground"" Value=""{StaticResource TextPrimary}""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""CheckBox"">
                    <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
                        <Border x:Name=""box"" Width=""17"" Height=""17"" CornerRadius=""5""
                                Background=""{StaticResource BgInput}""
                                BorderBrush=""#33415C"" BorderThickness=""1.4""
                                VerticalAlignment=""Center"">
                            <Path x:Name=""tick"" Data=""M 3.5,8 L 6.8,11.3 L 12.8,4.3""
                                  Stroke=""White"" StrokeThickness=""2""
                                  StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round""
                                  Visibility=""Collapsed""/>
                        </Border>
                        <ContentPresenter Margin=""8,0,0,0"" VerticalAlignment=""Center""/>
                    </StackPanel>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""box"" Property=""Background"" Value=""{StaticResource Accent}""/>
                            <Setter TargetName=""box"" Property=""BorderBrush"" Value=""{StaticResource Accent}""/>
                            <Setter TargetName=""tick"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""box"" Property=""BorderBrush"" Value=""{StaticResource AccentHover}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Minimal Dark Input -->
    <Style x:Key=""CleanInput"" TargetType=""TextBox"">
        <Setter Property=""Background"" Value=""{StaticResource BgInput}""/>
        <Setter Property=""Foreground"" Value=""{StaticResource TextPrimary}""/>
        <Setter Property=""CaretBrush"" Value=""{StaticResource Accent}""/>
        <Setter Property=""BorderBrush"" Value=""{StaticResource BorderLine}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""11,8""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TextBox"">
                    <Border x:Name=""b"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""{TemplateBinding BorderThickness}""
                            CornerRadius=""8"">
                        <ScrollViewer x:Name=""PART_ContentHost"" Margin=""1""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                            <Setter TargetName=""b"" Property=""BorderBrush"" Value=""{StaticResource Accent}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Slim Rounded ProgressBar -->
    <Style TargetType=""ProgressBar"">
        <Setter Property=""Background"" Value=""#1A2130""/>
        <Setter Property=""Foreground"" Value=""{StaticResource Accent}""/>
        <Setter Property=""Height"" Value=""5""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ProgressBar"">
                    <Grid>
                        <Border x:Name=""PART_Track"" Background=""{TemplateBinding Background}"" CornerRadius=""3""/>
                        <Border x:Name=""PART_Indicator"" Background=""{TemplateBinding Foreground}"" CornerRadius=""3"" HorizontalAlignment=""Left""/>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Minimal ScrollBar -->
    <Style TargetType=""ScrollBar"">
        <Setter Property=""Width"" Value=""6""/>
        <Setter Property=""MinWidth"" Value=""6""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ScrollBar"">
                    <Grid Background=""Transparent"">
                        <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
                            <Track.Thumb>
                                <Thumb>
                                    <Thumb.Template>
                                        <ControlTemplate TargetType=""Thumb"">
                                            <Border Background=""#293347"" CornerRadius=""3""/>
                                        </ControlTemplate>
                                    </Thumb.Template>
                                </Thumb>
                            </Track.Thumb>
                        </Track>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

</ResourceDictionary>";
    }
}
