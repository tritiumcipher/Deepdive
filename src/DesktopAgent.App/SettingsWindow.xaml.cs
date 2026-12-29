using System.Windows;
using DesktopAgent.Core.Models;

namespace DesktopAgent.App;

public partial class SettingsWindow : Window
{
    public AgentSettings Settings { get; }

    public SettingsWindow(AgentSettings settings)
    {
        InitializeComponent();
        Settings = settings;
        ProfileBox.SelectedIndex = settings.Profile switch
        {
            ResourceProfileKind.Balanced => 1,
            ResourceProfileKind.Custom => 2,
            _ => 0
        };
        ModelPathBox.Text = settings.ModelPath;
        RuntimeBox.Text = settings.LlamaRuntimeDirectory;
        ContextBox.Text = settings.ContextLength.ToString();
        ThreadsBox.Text = settings.CpuThreads.ToString();
        TokensBox.Text = settings.MaxGeneratedTokens.ToString();
        UnloadBox.Text = settings.ModelUnloadIdleSeconds.ToString();
        SpeedBox.SelectedIndex = settings.ActionSpeed switch
        {
            "Deliberate" => 0,
            "Fast" => 2,
            _ => 1
        };
        VoiceBox.IsChecked = settings.EnableVoice;
        VisionBox.IsChecked = settings.EnableVisionModel;
        RetainBox.IsChecked = settings.RetainCaptures;
    }

    public void SetResourceText(string text) => ResourceText.Text = text;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Settings.Profile = ProfileBox.SelectedIndex switch
        {
            1 => ResourceProfileKind.Balanced,
            2 => ResourceProfileKind.Custom,
            _ => ResourceProfileKind.LowMemory
        };
        Settings.ModelPath = ModelPathBox.Text.Trim();
        Settings.LlamaRuntimeDirectory = RuntimeBox.Text.Trim();
        Settings.ContextLength = Parse(ContextBox.Text, Settings.ContextLength);
        Settings.CpuThreads = Parse(ThreadsBox.Text, Settings.CpuThreads);
        Settings.MaxGeneratedTokens = Parse(TokensBox.Text, Settings.MaxGeneratedTokens);
        Settings.ModelUnloadIdleSeconds = Parse(UnloadBox.Text, Settings.ModelUnloadIdleSeconds);
        Settings.ActionSpeed = SpeedBox.SelectedIndex switch
        {
            0 => "Deliberate",
            2 => "Fast",
            _ => "Balanced"
        };
        Settings.EnableVoice = VoiceBox.IsChecked == true;
        Settings.EnableVisionModel = VisionBox.IsChecked == true;
        Settings.RetainCaptures = RetainBox.IsChecked == true;
        Settings.ShowFloatingAssistant = false;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private static int Parse(string text, int fallback) => int.TryParse(text, out var value) ? value : fallback;
}
