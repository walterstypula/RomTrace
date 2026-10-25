using System.ComponentModel;
using SsmLogger.Core;

namespace SsmLogger.App;

/// <summary>
/// An ordered list of folders, with buttons to add, remove and reorder them.
/// The Settings window has two: one for logger.json, one for device plugins.
/// </summary>
public partial class FolderListEditor : UserControl
{
    public FolderListEditor()
    {
        InitializeComponent();
        UpdateButtons();
    }

    /// <summary>
    /// What the Add dialog says it's for, e.g. "Pick a folder of device plugins".
    /// </summary>
    [DefaultValue("")]
    public string AddDescription { get; set; } = "";

    /// <summary>
    /// The folders, in order.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public List<string> Folders
    {
        get => folderList.Items.Cast<string>().ToList();
        set
        {
            folderList.Items.Clear();
            folderList.Items.AddRange(value.ToArray());
            UpdateButtons();
        }
    }

    private void addButton_Click(object sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog { Description = AddDescription, UseDescriptionForTitle = true };
        if (folderList.SelectedItem is string selected)
        {
            dialog.InitialDirectory = AppSettings.ExpandPath(selected);
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        // Already in the list? Just point at it.
        int index = folderList.Items.IndexOf(dialog.SelectedPath);
        if (index < 0)
        {
            index = folderList.Items.Add(dialog.SelectedPath);
        }

        folderList.SelectedIndex = index;
    }

    private void removeButton_Click(object sender, EventArgs e)
    {
        int index = folderList.SelectedIndex;
        folderList.Items.RemoveAt(index);
        folderList.SelectedIndex = Math.Min(index, folderList.Items.Count - 1); // -1 when the list is empty
    }

    private void moveUpButton_Click(object sender, EventArgs e) => MoveSelected(-1);

    private void moveDownButton_Click(object sender, EventArgs e) => MoveSelected(+1);

    private void folderList_SelectedIndexChanged(object sender, EventArgs e) => UpdateButtons();

    private void MoveSelected(int by)
    {
        int index = folderList.SelectedIndex;
        object folder = folderList.Items[index];
        folderList.Items.RemoveAt(index);
        folderList.Items.Insert(index + by, folder);
        folderList.SelectedIndex = index + by;
    }

    private void UpdateButtons()
    {
        int index = folderList.SelectedIndex;
        removeButton.Enabled = index >= 0;
        moveUpButton.Enabled = index > 0;
        moveDownButton.Enabled = index >= 0 && index < folderList.Items.Count - 1;
    }
}
