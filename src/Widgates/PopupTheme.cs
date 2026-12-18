using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace Widgates
{
    internal static class PopupTheme
    {
        internal static void ApplyMenu(ContextMenu menu, bool scroll = false, UiPalette palette = null)
        {
            var p = palette ?? ThemePalette.Global;
            menu.Foreground = p.Text; menu.Background = Brushes.Transparent;
            var template = new ControlTemplate(typeof(ContextMenu));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, p.PopupSurface); border.SetValue(Border.BorderBrushProperty, p.PopupBorder);
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1)); border.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            border.SetValue(UIElement.ClipToBoundsProperty, true);
            var layers = new FrameworkElementFactory(typeof(Grid));
            var glass = new FrameworkElementFactory(typeof(Border)); glass.Name = "PopupGlass";
            glass.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            glass.SetValue(Border.BackgroundProperty, p.LiquidSheen);
            glass.SetValue(Border.BorderBrushProperty, p.LiquidBevel);
            glass.SetValue(Border.BorderThicknessProperty, new Thickness(2.5));
            glass.SetValue(UIElement.IsHitTestVisibleProperty, false);
            glass.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            layers.AppendChild(glass);
            var items = new FrameworkElementFactory(typeof(ItemsPresenter));
            items.SetValue(FrameworkElement.MarginProperty, new Thickness(6));
            if (scroll)
            {
                var viewport = new FrameworkElementFactory(typeof(ScrollViewer));
                viewport.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
                viewport.AppendChild(items);
                layers.AppendChild(viewport);
            }
            else layers.AppendChild(items);
            border.AppendChild(layers); template.VisualTree = border; menu.Template = template;
            menu.Opened += (_, __) =>
            {
                var overlay = menu.Template.FindName("PopupGlass", menu) as Border;
                if (overlay != null) overlay.Visibility = p.HasBackdrop ? Visibility.Visible : Visibility.Collapsed;
            };
            GlassBackdrop.AttachMenu(menu, () => p.HasBackdrop, () => p.BackdropBlurIntensity);
            var style = new Style(typeof(MenuItem)); style.Setters.Add(new Setter(Control.ForegroundProperty, p.Text));
            var itemTemplate = new ControlTemplate(typeof(MenuItem));
            var itemBorder = new FrameworkElementFactory(typeof(Border)); itemBorder.Name = "Highlight"; itemBorder.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            itemBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(8)); itemBorder.SetValue(Border.PaddingProperty, new Thickness(10, scroll ? 5 : 8, 10, scroll ? 5 : 8));
            var row = new FrameworkElementFactory(typeof(DockPanel));
            var arrow = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "SubmenuArrow");
            arrow.SetValue(DockPanel.DockProperty, Dock.Right);
            arrow.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 2.5,1 L 6,4.5 L 2.5,8"));
            arrow.SetValue(System.Windows.Shapes.Path.StrokeProperty, p.Muted);
            arrow.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 1.5);
            arrow.SetValue(System.Windows.Shapes.Path.StrokeStartLineCapProperty, PenLineCap.Round);
            arrow.SetValue(System.Windows.Shapes.Path.StrokeEndLineCapProperty, PenLineCap.Round);
            arrow.SetValue(System.Windows.Shapes.Path.StrokeLineJoinProperty, PenLineJoin.Round);
            arrow.SetValue(FrameworkElement.WidthProperty, 8.0);
            arrow.SetValue(FrameworkElement.HeightProperty, 9.0);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 0, 0));
            arrow.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            row.AppendChild(arrow);
            var label = new FrameworkElementFactory(typeof(ContentPresenter)); label.SetValue(ContentPresenter.ContentSourceProperty, "Header"); label.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            row.AppendChild(label);
            itemBorder.AppendChild(row);
            var itemRoot = new FrameworkElementFactory(typeof(Grid));
            itemRoot.AppendChild(itemBorder);
            var submenu = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.Popup), "PART_Popup");
            submenu.SetValue(System.Windows.Controls.Primitives.Popup.PlacementProperty, System.Windows.Controls.Primitives.PlacementMode.Right);
            submenu.SetValue(System.Windows.Controls.Primitives.Popup.AllowsTransparencyProperty, true);
            submenu.SetValue(System.Windows.Controls.Primitives.Popup.IsOpenProperty, new TemplateBindingExtension(MenuItem.IsSubmenuOpenProperty));
            var submenuSurface = new FrameworkElementFactory(typeof(Border));
            submenuSurface.SetValue(Border.BackgroundProperty, p.TooltipSurface);
            submenuSurface.SetValue(Border.BorderBrushProperty, p.PopupBorder);
            submenuSurface.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            submenuSurface.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            submenuSurface.SetValue(Border.PaddingProperty, new Thickness(5));
            submenuSurface.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
            submenu.AppendChild(submenuSurface);
            itemRoot.AppendChild(submenu);
            itemTemplate.VisualTree = itemRoot;
            var hasSubmenu = new Trigger { Property = ItemsControl.HasItemsProperty, Value = true };
            hasSubmenu.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "SubmenuArrow"));
            itemTemplate.Triggers.Add(hasSubmenu);
            var selected = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true }; selected.Setters.Add(new Setter(Border.BackgroundProperty, p.Hover, "Highlight")); itemTemplate.Triggers.Add(selected);
            style.Setters.Add(new Setter(Control.TemplateProperty, itemTemplate)); menu.Resources[typeof(MenuItem)] = style;
            var separator = new Style(typeof(Separator)); var separatorTemplate = new ControlTemplate(typeof(Separator));
            separator.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch));
            separator.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0)));
            var line = new FrameworkElementFactory(typeof(Border)); line.SetValue(Border.BackgroundProperty, p.Stroke); line.SetValue(FrameworkElement.HeightProperty, 1.0); line.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 4, 8, 4));
            separatorTemplate.VisualTree = line; separator.Setters.Add(new Setter(Control.TemplateProperty, separatorTemplate)); menu.Resources[typeof(Separator)] = separator;
        }

        internal static void DelayTooltip(DependencyObject target)
        {
            ToolTipService.SetInitialShowDelay(target, 1500);
            ToolTipService.SetBetweenShowDelay(target, 0);
            ToolTipService.SetShowDuration(target, 5000);
        }

        internal static void ApplyControls(ResourceDictionary target, UiPalette palette = null)
        {
            var p = palette ?? ThemePalette.Global;
            var resources = (ResourceDictionary)XamlReader.Parse(Templates);
            PopulatePaletteResources(resources, p);
            target.MergedDictionaries.Add(resources);
        }

        internal static void ApplyScrollBars(ResourceDictionary target, UiPalette palette = null)
        {
            var p = palette ?? ThemePalette.Global;
            // Scope the themed vertical bar to the viewport without restyling its buttons.
            var resources = new ResourceDictionary();
            ApplyControls(resources, p);
            target["MenuMuted"] = p.Muted;
            target["EmptyRepeat"] = resources["EmptyRepeat"];
            target[typeof(System.Windows.Controls.Primitives.ScrollBar)] = resources[typeof(System.Windows.Controls.Primitives.ScrollBar)];
        }

        internal static void ApplySlider(Slider slider, UiPalette palette = null)
        {
            var p = palette ?? ThemePalette.Global;
            var resources = (ResourceDictionary)XamlReader.Parse(Templates);
            PopulatePaletteResources(resources, p);
            slider.Resources.MergedDictionaries.Add(resources);
            slider.Style = (Style)resources[typeof(Slider)];
            DelayTooltip(slider);
        }

        internal static void ApplyTooltips(ResourceDictionary resources, UiPalette palette = null)
        {
            var p = palette ?? ThemePalette.Global;
            var style = new Style(typeof(ToolTip));
            style.Setters.Add(new Setter(Control.ForegroundProperty, p.Text));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 11.0));
            var template = new ControlTemplate(typeof(ToolTip));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, p.TooltipSurface);
            border.SetValue(Border.BorderBrushProperty, p.PopupBorder);
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            border.SetValue(Border.PaddingProperty, new Thickness(10, 6, 10, 6));
            border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            template.VisualTree = border;
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            resources[typeof(ToolTip)] = style;
        }

        private static void PopulatePaletteResources(ResourceDictionary resources, UiPalette p)
        {
            resources["MenuSurface"] = p.Surface;
            resources["MenuText"] = p.Text;
            resources["MenuMuted"] = p.Muted;
            resources["MenuStroke"] = p.Stroke;
            resources["MenuTrack"] = p.ControlTrack;
            resources["MenuBorder"] = p.ControlBorder;
            resources["MenuKnob"] = p.ToggleKnob;
            resources["MenuKnobBorder"] = p.ToggleKnobBorder;
            resources["MenuHover"] = p.Hover;
            resources["MenuAccent"] = p.Accent;
            resources["MenuAccentInk"] = p.AccentInk;
            resources["MenuCard"] = p.Card;
            resources["MenuShelf"] = p.Shelf;
            resources["MenuPopupBorder"] = p.PopupBorder;
        }

        private const string Templates = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style TargetType='{x:Type Expander}'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type Expander}'>
      <StackPanel>
        <ToggleButton x:Name='Header' Content='{TemplateBinding Header}' ContentTemplate='{TemplateBinding HeaderTemplate}'
                      Foreground='{DynamicResource MenuText}' HorizontalContentAlignment='Stretch'
                      IsChecked='{Binding IsExpanded, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}'
                      AutomationProperties.Name='{Binding Header, RelativeSource={RelativeSource TemplatedParent}}'>
          <ToggleButton.Template><ControlTemplate TargetType='{x:Type ToggleButton}'>
            <Border x:Name='HeaderSurface' Background='{DynamicResource MenuCard}' BorderBrush='{DynamicResource MenuPopupBorder}' BorderThickness='1' CornerRadius='14' Padding='17,13' Cursor='Hand'>
              <Grid>
                <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
                <ContentPresenter Grid.Column='0' VerticalAlignment='Center' RecognizesAccessKey='True' TextElement.FontWeight='SemiBold' TextElement.FontSize='13'/>
                <Border x:Name='ChevronBadge' Grid.Column='1' Width='26' Height='26' CornerRadius='8' Background='Transparent' VerticalAlignment='Center' Margin='12,0,-4,0'>
                  <Path x:Name='Chevron' Data='M 1.5,3.25 L 5,6.75 L 8.5,3.25' Stroke='{DynamicResource MenuMuted}' StrokeThickness='1.6'
                        StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round'
                        Width='10' Height='10' HorizontalAlignment='Center' VerticalAlignment='Center' SnapsToDevicePixels='True'/>
                </Border>
              </Grid>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsChecked' Value='True'>
                <Setter TargetName='Chevron' Property='Data' Value='M 1.5,6.75 L 5,3.25 L 8.5,6.75'/>
                <Setter TargetName='Chevron' Property='Stroke' Value='{DynamicResource MenuText}'/>
              </Trigger>
              <Trigger Property='IsMouseOver' Value='True'>
                <Setter TargetName='HeaderSurface' Property='Background' Value='{DynamicResource MenuHover}'/>
                <Setter TargetName='Chevron' Property='Stroke' Value='{DynamicResource MenuText}'/>
              </Trigger>
              <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='HeaderSurface' Property='BorderBrush' Value='{DynamicResource MenuAccent}'/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate></ToggleButton.Template>
        </ToggleButton>
        <ContentPresenter x:Name='Body' Visibility='Collapsed' ContentSource='Content'/>
      </StackPanel>
      <ControlTemplate.Triggers>
        <Trigger Property='IsExpanded' Value='True'><Setter TargetName='Body' Property='Visibility' Value='Visible'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='{x:Type CheckBox}'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type CheckBox}'>
      <Grid Background='Transparent'>
        <Border x:Name='Rail' Background='{DynamicResource MenuTrack}' BorderBrush='{DynamicResource MenuBorder}' BorderThickness='1' CornerRadius='12' Height='24'/>
        <Border x:Name='Knob' Background='{DynamicResource MenuKnob}' BorderBrush='{DynamicResource MenuKnobBorder}' BorderThickness='1' Width='18' Height='18' CornerRadius='9' HorizontalAlignment='Left' Margin='3,0'/>
        <Border x:Name='Focus' BorderBrush='Transparent' BorderThickness='1.5' CornerRadius='12'/>
      </Grid>
      <ControlTemplate.Triggers>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='Rail' Property='Background' Value='{DynamicResource MenuAccent}'/><Setter TargetName='Rail' Property='BorderBrush' Value='{DynamicResource MenuAccent}'/><Setter TargetName='Knob' Property='HorizontalAlignment' Value='Right'/></Trigger>
        <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Focus' Property='BorderBrush' Value='{DynamicResource MenuText}'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='EmptyRepeat' TargetType='{x:Type RepeatButton}'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type RepeatButton}'>
      <Border Background='Transparent'/>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='RoundedFocusVisual'>
    <Setter Property='Control.Template'><Setter.Value><ControlTemplate>
      <Border BorderBrush='{DynamicResource MenuAccent}' BorderThickness='1.5' CornerRadius='8' IsHitTestVisible='False'/>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='MorfCheckBox' TargetType='{x:Type CheckBox}'>
    <Setter Property='Foreground' Value='{DynamicResource MenuText}'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource RoundedFocusVisual}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type CheckBox}'>
      <StackPanel Orientation='Horizontal' Background='Transparent' VerticalAlignment='Center'>
        <Border x:Name='Box' Width='16' Height='16' CornerRadius='4' Background='{DynamicResource MenuCard}' BorderBrush='{DynamicResource MenuBorder}' BorderThickness='1' VerticalAlignment='Center' Margin='0,0,7,0'>
          <Path x:Name='Mark' Data='M 3,8 L 6.5,11.5 L 13,4.5' Stroke='{DynamicResource MenuAccentInk}' StrokeThickness='1.8' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/>
        </Border>
        <ContentPresenter VerticalAlignment='Center' RecognizesAccessKey='True'/>
      </StackPanel>
      <ControlTemplate.Triggers>
        <Trigger Property='IsChecked' Value='True'>
          <Setter TargetName='Box' Property='Background' Value='{DynamicResource MenuAccent}'/>
          <Setter TargetName='Box' Property='BorderBrush' Value='{DynamicResource MenuAccent}'/>
          <Setter TargetName='Mark' Property='Visibility' Value='Visible'/>
        </Trigger>
        <Trigger Property='IsMouseOver' Value='True'>
          <Setter TargetName='Box' Property='BorderBrush' Value='{DynamicResource MenuAccent}'/>
        </Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='MorfPasswordBox' TargetType='{x:Type PasswordBox}'>
    <Setter Property='Foreground' Value='{DynamicResource MenuText}'/>
    <Setter Property='CaretBrush' Value='{DynamicResource MenuText}'/>
    <Setter Property='Padding' Value='7,3'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource RoundedFocusVisual}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type PasswordBox}'>
      <Border x:Name='Field' Background='{DynamicResource MenuCard}' BorderBrush='{DynamicResource MenuBorder}' BorderThickness='1' CornerRadius='8' Padding='{TemplateBinding Padding}'>
        <ScrollViewer x:Name='PART_ContentHost' VerticalScrollBarVisibility='Hidden' HorizontalScrollBarVisibility='Hidden'/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='Field' Property='BorderBrush' Value='{DynamicResource MenuAccent}'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='MorfTextBox' TargetType='{x:Type TextBox}'>
    <Setter Property='Foreground' Value='{DynamicResource MenuText}'/>
    <Setter Property='CaretBrush' Value='{DynamicResource MenuText}'/>
    <Setter Property='SelectionBrush' Value='{DynamicResource MenuAccent}'/>
    <Setter Property='Background' Value='{DynamicResource MenuShelf}'/>
    <Setter Property='BorderBrush' Value='{DynamicResource MenuBorder}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type TextBox}'>
      <Border x:Name='Field' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='9' Padding='{TemplateBinding Padding}'>
        <ScrollViewer x:Name='PART_ContentHost' Focusable='False' VerticalScrollBarVisibility='{TemplateBinding VerticalScrollBarVisibility}' HorizontalScrollBarVisibility='{TemplateBinding HorizontalScrollBarVisibility}'/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='Field' Property='BorderBrush' Value='{DynamicResource MenuAccent}'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='{x:Type Slider}'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource RoundedFocusVisual}'/>
    <Setter Property='MinHeight' Value='28'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type Slider}'>
      <Grid Background='Transparent'>
        <Border Height='5' CornerRadius='2.5' Background='{DynamicResource MenuTrack}' Margin='14,0'/>
        <Track x:Name='PART_Track' Minimum='{TemplateBinding Minimum}' Maximum='{TemplateBinding Maximum}'
               Value='{TemplateBinding Value}' Orientation='Horizontal'>
          <Track.DecreaseRepeatButton><RepeatButton Command='{x:Static Slider.DecreaseLarge}' Focusable='False'>
            <RepeatButton.Template><ControlTemplate TargetType='{x:Type RepeatButton}'>
              <Grid Background='Transparent'><Border Height='5' CornerRadius='2.5' Background='{DynamicResource MenuAccent}' Margin='14,0,0,0'/></Grid>
            </ControlTemplate></RepeatButton.Template>
          </RepeatButton></Track.DecreaseRepeatButton>
          <Track.Thumb><Thumb Width='28' Height='28' Focusable='False'>
            <Thumb.Template><ControlTemplate TargetType='{x:Type Thumb}'>
              <Grid Background='Transparent'><Border x:Name='Handle' Width='17' Height='17' CornerRadius='9' HorizontalAlignment='Center' VerticalAlignment='Center' Background='{DynamicResource MenuText}' BorderBrush='{DynamicResource MenuBorder}' BorderThickness='1'/></Grid>
              <ControlTemplate.Triggers>
                <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Handle' Property='Width' Value='20'/><Setter TargetName='Handle' Property='Height' Value='20'/></Trigger>
                <Trigger Property='IsDragging' Value='True'><Setter TargetName='Handle' Property='Width' Value='20'/><Setter TargetName='Handle' Property='Height' Value='20'/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate></Thumb.Template>
          </Thumb></Track.Thumb>
          <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource EmptyRepeat}' Command='{x:Static Slider.IncreaseLarge}'/></Track.IncreaseRepeatButton>
        </Track>
      </Grid>
      <ControlTemplate.Triggers>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='{x:Type ScrollBar}'>
    <Setter Property='OverridesDefaultStyle' Value='True'/><Setter Property='Width' Value='11'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type ScrollBar}'>
      <Track x:Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'
             Minimum='{TemplateBinding Minimum}' Maximum='{TemplateBinding Maximum}' Value='{TemplateBinding Value}' ViewportSize='{TemplateBinding ViewportSize}'>
        <Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource EmptyRepeat}' Command='{x:Static ScrollBar.PageUpCommand}'/></Track.DecreaseRepeatButton>
        <Track.Thumb><Thumb Focusable='False'><Thumb.Template><ControlTemplate TargetType='{x:Type Thumb}'>
          <Border Background='{DynamicResource MenuMuted}' CornerRadius='3' Margin='3,1'/>
        </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource EmptyRepeat}' Command='{x:Static ScrollBar.PageDownCommand}'/></Track.IncreaseRepeatButton>
      </Track>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }
}
