using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace CaiDesktop
{
    internal static class AssistantCards
    {
        internal static UIElement Build(
            string icon,
            string title,
            string detail,
            IEnumerable<(string label, Action invoke)> actions)
        {
            var content = new StackPanel();
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition());
            var mark = new Border
            {
                Background = Desk.Brush("SurfaceRaised"),
                CornerRadius = new CornerRadius(8),
                Width = 32,
                Height = 32,
                Margin = new Thickness(0, 0, 11, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = FluentIcons.Create(icon ?? "Document", 17, Desk.Brush("TextAccent"))
            };
            header.Children.Add(mark);
            var heading = new TextBlock
            {
                Text = title,
                FontFamily = new FontFamily("Georgia"),
                FontSize = 19,
                Foreground = Desk.Brush("TextPrimary"),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(heading, 1);
            header.Children.Add(heading);
            content.Children.Add(header);

            if (!string.IsNullOrWhiteSpace(detail))
            {
                content.Children.Add(new TextBlock
                {
                    Text = detail,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Desk.Brush("TextSecondary"),
                    FontSize = 13,
                    Margin = new Thickness(0, 8, 0, 2)
                });
            }

            var buttons = new WrapPanel { Margin = new Thickness(-3, 8, 0, 0) };
            var failure = new TextBlock
            {
                Visibility = Visibility.Collapsed,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Desk.Brush("TextAccent"),
                Margin = new Thickness(0, 6, 0, 0)
            };
            AutomationProperties.SetLiveSetting(failure, AutomationLiveSetting.Polite);
            if (actions != null)
            {
                foreach (var (label, invoke) in actions)
                {
                    if (invoke == null || string.IsNullOrWhiteSpace(label))
                        continue;

                    var action = new Button
                    {
                        Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
                        Padding = new Thickness(10, 6, 10, 6),
                        MinHeight = 32,
                        Margin = new Thickness(3, 3, 3, 0),
                        Background = Desk.Brush("SurfaceRaised")
                    };
                    AutomationProperties.SetName(action, label);
                    action.Click += (sender, args) =>
                    {
                        failure.Visibility = Visibility.Collapsed;
                        try
                        {
                            invoke();
                        }
                        catch (Exception error)
                        {
                            failure.Text = error.GetBaseException().Message;
                            failure.Visibility = Visibility.Visible;
                            UIElementAutomationPeer.CreatePeerForElement(failure)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                        }
                    };
                    buttons.Children.Add(action);
                }
            }
            if (buttons.Children.Count > 0)
            {
                content.Children.Add(buttons);
                content.Children.Add(failure);
            }

            return new Border
            {
                Child = content,
                MaxWidth = 680,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = Desk.Brush("Surface"),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(13, 12, 13, 12),
                Margin = new Thickness(8, 3, 8, 10)
            };
        }
    }
}
