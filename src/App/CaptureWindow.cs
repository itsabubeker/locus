using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Locus.Core;

namespace Locus.App
{
    /// <summary>
    /// The quick capture input. It is created once and then hidden and shown, so it opens instantly.
    /// </summary>
    sealed class CaptureWindow
    {
        private const string DefaultHint = "@project   #tag   ! high   !! urgent   Ctrl+Enter for backlog";

        private readonly Workspace workspace;
        private readonly ImageStore images;
        private readonly List<string> pasted = new List<string>();
        private readonly Window window;
        private readonly TextBox input;
        private readonly ListBox suggestions;
        private readonly ItemsControl chips;
        private readonly TextBlock hint;
        private readonly UIElement placeholder;
        private readonly IntPtr handle;

        private Completion completion;
        private IntPtr previousWindow;

        public CaptureWindow(Workspace workspace, ImageStore images)
        {
            this.images = images;
            this.workspace = workspace;
            window = (Window)Program.LoadXaml("CaptureWindow.xaml");
            input = (TextBox)window.FindName("Input");
            suggestions = (ListBox)window.FindName("Suggestions");
            chips = (ItemsControl)window.FindName("Chips");
            hint = (TextBlock)window.FindName("Hint");
            placeholder = (UIElement)window.FindName("Placeholder");

            input.TextChanged += (s, e) => Refresh();
            input.SelectionChanged += (s, e) => Refresh();
            input.PreviewKeyDown += OnKeyDown;
            DataObject.AddPastingHandler(input, OnPaste);
            images.HandlePaste(input, names => { pasted.AddRange(names); Refresh(); });
            suggestions.PreviewMouseLeftButtonDown += OnSuggestionClick;
            // Clicking elsewhere hides the window but keeps the text for next time.
            window.Deactivated += (s, e) => window.Hide();
            window.Closing += (s, e) => { e.Cancel = true; Cancel(); };

            // Draw it once off-screen, so the first real use is fast too.
            handle = new WindowInteropHelper(window).EnsureHandle();
            // Without the GPU this small window opens faster, and Locus needs less memory in the tray.
            HwndSource.FromHwnd(handle).CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
            window.Show();
            window.Hide();
            window.ShowActivated = true;
        }

        public void Toggle()
        {
            if (window.IsVisible)
            {
                HideAndReturn();
                return;
            }

            previousWindow = Native.GetForegroundWindow();
            Refresh();
            Native.PlaceOnActiveScreen(handle, window.Width);
            window.Show();
            window.Activate();
            Native.SetForegroundWindow(handle);
            input.Focus();
            input.CaretIndex = input.Text.Length;
        }

        private void HideAndReturn()
        {
            window.Hide();
            // Otherwise Windows may bring the Locus board forward instead of the app in use.
            Native.SetForegroundWindow(previousWindow);
        }

        private void Cancel()
        {
            images.Delete(pasted);
            Close();
        }

        private void Close()
        {
            pasted.Clear();
            input.Clear();
            HideAndReturn();
        }

        private void Save(Status status)
        {
            var capture = workspace.Parse(input.Text);
            if (capture.Title == "")
            {
                chips.Visibility = Visibility.Collapsed;
                hint.Visibility = Visibility.Visible;
                hint.Text = "Type a title for the task first";
                return;
            }
            var attached = pasted.ToList();
            Close();
            workspace.Add(capture, null, status, attached);
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            var selected = suggestions.SelectedItem as Suggestion;
            if (e.Key == Key.Escape) Cancel();
            else if (e.Key == Key.Enter)
            {
                if (Keyboard.Modifiers == ModifierKeys.Control) Save(Status.Backlog);
                else if (completion == null || selected == null || selected.AlreadyTyped) Save(Status.Todo);
                else Accept(selected);
            }
            else if (e.Key == Key.Tab)
            {
                if (completion != null && selected != null) Accept(selected);
            }
            else if (completion != null && (e.Key == Key.Down || e.Key == Key.Up))
            {
                var count = completion.Items.Count;
                suggestions.SelectedIndex = (suggestions.SelectedIndex + (e.Key == Key.Down ? 1 : count - 1)) % count;
            }
            else return;
            e.Handled = true;
        }

        private void OnSuggestionClick(object sender, MouseButtonEventArgs e)
        {
            var item = ItemsControl.ContainerFromElement(suggestions, (DependencyObject)e.OriginalSource) as ListBoxItem;
            if (item != null) Accept((Suggestion)item.Content);
            e.Handled = true;
        }

        private void Accept(Suggestion suggestion)
        {
            int caret;
            input.Text = completion.Apply(suggestion, out caret);
            input.CaretIndex = caret;
        }

        /// <summary>A text box keeps only the first pasted line. Join the lines instead.</summary>
        private void OnPaste(object sender, DataObjectPastingEventArgs e)
        {
            var text = e.DataObject.GetData(DataFormats.UnicodeText) as string;
            if (text == null) return;
            var line = string.Join(" ", text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            e.DataObject = new DataObject(DataFormats.UnicodeText, line);
        }

        /// <summary>Below the input: suggestions, or what the text will be filed under, or a hint.</summary>
        private void Refresh()
        {
            completion = input.SelectionLength == 0 ? Completion.At(workspace, input.Text, input.CaretIndex) : null;
            suggestions.ItemsSource = completion == null ? null : completion.Items;
            suggestions.SelectedIndex = completion == null ? -1 : 0;

            var capture = workspace.Parse(input.Text);
            var parts = new List<Suggestion>();
            if (capture.Project != null) parts.Add(Suggestion.ForProject(workspace, capture.Project));
            parts.AddRange(capture.Tags.Select(Suggestion.ForTag));
            if (capture.Priority != Priority.None) parts.Add(Suggestion.ForPriority(capture.Priority));
            if (pasted.Count > 0) parts.Add(new Suggestion { Name = pasted.Count == 1 ? "1 image" : pasted.Count + " images" });
            chips.ItemsSource = parts;

            hint.Text = DefaultHint;
            placeholder.Visibility = ShowIf(input.Text == "");
            suggestions.Visibility = ShowIf(completion != null);
            chips.Visibility = ShowIf(completion == null && parts.Count > 0);
            hint.Visibility = ShowIf(completion == null && parts.Count == 0);
        }

        private static Visibility ShowIf(bool condition)
        {
            return condition ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
