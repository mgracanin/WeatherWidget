using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace WeatherWidget;

internal static class ForecastLocationStyle
{
    private static readonly ControlTemplate PickerTemplate = (ControlTemplate)
        XamlReader.Parse(
            """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ComboBox">
              <Grid>
                <ToggleButton Focusable="False" ClickMode="Press"
                              IsChecked="{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}">
                  <ToggleButton.Template>
                    <ControlTemplate TargetType="ToggleButton">
                      <Border Background="Transparent" />
                    </ControlTemplate>
                  </ToggleButton.Template>
                </ToggleButton>
                <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                        BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="5" IsHitTestVisible="False">
                  <DockPanel Margin="9,3">
                    <TextBlock DockPanel.Dock="Right" Text="▾" Margin="8,0,0,0" VerticalAlignment="Center"/>
                    <ContentPresenter Content="{TemplateBinding SelectionBoxItem}"
                                      ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}"
                                      VerticalAlignment="Center" ClipToBounds="True"/>
                  </DockPanel>
                </Border>
                <Popup x:Name="PART_Popup" IsOpen="{TemplateBinding IsDropDownOpen}"
                       Placement="Bottom" AllowsTransparency="True" Focusable="False">
                  <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                          BorderThickness="1" CornerRadius="5" Padding="3" MinWidth="{TemplateBinding ActualWidth}">
                    <ScrollViewer MaxHeight="270" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled">
                      <ItemsPresenter />
                    </ScrollViewer>
                  </Border>
                </Popup>
              </Grid>
              <ControlTemplate.Triggers>
                <Trigger Property="IsKeyboardFocusWithin" Value="True">
                  <Setter Property="BorderThickness" Value="2"/>
                </Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """
        );

    private static readonly DataTemplate CityNameTemplate = (DataTemplate)
        XamlReader.Parse(
            """
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <TextBlock Text="{Binding Name}" TextTrimming="CharacterEllipsis" />
            </DataTemplate>
            """
        );

    private static readonly ControlTemplate ItemTemplate = (ControlTemplate)
        XamlReader.Parse(
            """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ComboBoxItem">
              <Border x:Name="Row" Background="Transparent" Padding="8,5" CornerRadius="3">
                <ContentPresenter />
              </Border>
              <ControlTemplate.Triggers>
                <Trigger Property="IsSelected" Value="True">
                  <Setter TargetName="Row" Property="Background" Value="{Binding Background, RelativeSource={RelativeSource TemplatedParent}}"/>
                </Trigger>
                <Trigger Property="IsHighlighted" Value="True">
                  <Setter TargetName="Row" Property="Background" Value="{Binding Background, RelativeSource={RelativeSource TemplatedParent}}"/>
                </Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """
        );

    internal static ComboBox Create(ThemeDefinition theme)
    {
        bool light = theme.Id is "paper" or "nordic";
        var background = new SolidColorBrush(light ? Color.FromRgb(248, 249, 245) : Color.FromRgb(26, 39, 50));
        background.Freeze();
        var rows = new Style(typeof(ComboBoxItem));
        rows.Setters.Add(new Setter(Control.TemplateProperty, ItemTemplate));
        rows.Setters.Add(new Setter(Control.ForegroundProperty, theme.ForegroundBrush));
        rows.Setters.Add(new Setter(Control.BackgroundProperty, theme.SelectionBrush));
        return new ComboBox
        {
            Width = 216,
            MinHeight = 27,
            FontSize = 14,
            Template = PickerTemplate,
            ItemTemplate = CityNameTemplate,
            ItemContainerStyle = rows,
            Foreground = theme.ForegroundBrush,
            Background = background,
            BorderBrush = theme.AccentBrush,
            BorderThickness = new Thickness(1),
        };
    }
}
