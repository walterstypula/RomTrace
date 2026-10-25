using SsmLogger.Core;

namespace SsmLogger.App;

/// <summary>
/// Where SsmLogger saves log files, and where it looks for logger.json and device plugins.
/// MainForm saves what the user picks to settings.json.
/// </summary>
public partial class SettingsForm : Form
{
    public SettingsForm(AppSettings settings)
    {
        InitializeComponent();
        logFolderTextBox.Text = settings.LogFolder;
        definitionFoldersEditor.Folders = settings.DefinitionFolders;
        pluginFoldersEditor.Folders = settings.PluginFolders;
        settingsPathLabel.Text = $"Saved in {AppSettings.SettingsPath}";
    }

    /// <summary>
    /// The settings as the user left them. Read this once ShowDialog returns OK.
    /// </summary>
    public AppSettings Settings => new()
    {
        LogFolder = logFolderTextBox.Text.Trim(),
        DefinitionFolders = definitionFoldersEditor.Folders,
        PluginFolders = pluginFoldersEditor.Folders,
    };

    private void browseLogFolderButton_Click(object sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Pick where to save log files",
            UseDescriptionForTitle = true,
            InitialDirectory = AppSettings.ExpandPath(logFolderTextBox.Text),
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            logFolderTextBox.Text = dialog.SelectedPath;
        }
    }

    private void okButton_Click(object sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(logFolderTextBox.Text))
        {
            MessageBox.Show(this, "Pick a folder to save log files in.", "No log folder", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        DialogResult = DialogResult.OK; // closes the window
    }
}
