namespace SsmLogger.App;

partial class SettingsForm
{
    /// <summary>
    ///  Required designer variable.
    /// </summary>
    private System.ComponentModel.IContainer components = null;

    /// <summary>
    ///  Clean up any resources being used.
    /// </summary>
    /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
        {
            components.Dispose();
        }
        base.Dispose(disposing);
    }

    #region Windows Form Designer generated code

    /// <summary>
    ///  Required method for Designer support - do not modify
    ///  the contents of this method with the code editor.
    /// </summary>
    private void InitializeComponent()
    {
        layoutPanel = new TableLayoutPanel();
        logFolderLabel = new Label();
        logFolderTextBox = new TextBox();
        browseLogFolderButton = new Button();
        definitionFoldersLabel = new Label();
        definitionFoldersEditor = new FolderListEditor();
        pluginFoldersLabel = new Label();
        pluginFoldersEditor = new FolderListEditor();
        settingsPathLabel = new Label();
        buttonPanel = new FlowLayoutPanel();
        cancelButton = new Button();
        okButton = new Button();
        layoutPanel.SuspendLayout();
        buttonPanel.SuspendLayout();
        SuspendLayout();
        //
        // layoutPanel
        //
        layoutPanel.ColumnCount = 2;
        layoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layoutPanel.ColumnStyles.Add(new ColumnStyle());
        layoutPanel.Controls.Add(logFolderLabel, 0, 0);
        layoutPanel.Controls.Add(logFolderTextBox, 0, 1);
        layoutPanel.Controls.Add(browseLogFolderButton, 1, 1);
        layoutPanel.Controls.Add(definitionFoldersLabel, 0, 2);
        layoutPanel.Controls.Add(definitionFoldersEditor, 0, 3);
        layoutPanel.Controls.Add(pluginFoldersLabel, 0, 4);
        layoutPanel.Controls.Add(pluginFoldersEditor, 0, 5);
        layoutPanel.Controls.Add(settingsPathLabel, 0, 6);
        layoutPanel.Controls.Add(buttonPanel, 0, 7);
        layoutPanel.Dock = DockStyle.Fill;
        layoutPanel.Location = new Point(0, 0);
        layoutPanel.Name = "layoutPanel";
        layoutPanel.Padding = new Padding(9);
        layoutPanel.RowCount = 8;
        layoutPanel.RowStyles.Add(new RowStyle());
        layoutPanel.RowStyles.Add(new RowStyle());
        layoutPanel.RowStyles.Add(new RowStyle());
        layoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        layoutPanel.RowStyles.Add(new RowStyle());
        layoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        layoutPanel.RowStyles.Add(new RowStyle());
        layoutPanel.RowStyles.Add(new RowStyle());
        layoutPanel.Size = new Size(624, 520);
        layoutPanel.TabIndex = 0;
        //
        // logFolderLabel
        //
        logFolderLabel.AutoSize = true;
        layoutPanel.SetColumnSpan(logFolderLabel, 2);
        logFolderLabel.Location = new Point(12, 9);
        logFolderLabel.Name = "logFolderLabel";
        logFolderLabel.Padding = new Padding(0, 3, 0, 3);
        logFolderLabel.Size = new Size(104, 21);
        logFolderLabel.TabIndex = 0;
        logFolderLabel.Text = "Save log files in:";
        //
        // logFolderTextBox
        //
        logFolderTextBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        logFolderTextBox.Location = new Point(12, 34);
        logFolderTextBox.Name = "logFolderTextBox";
        logFolderTextBox.Size = new Size(497, 23);
        logFolderTextBox.TabIndex = 1;
        //
        // browseLogFolderButton
        //
        browseLogFolderButton.Location = new Point(515, 33);
        browseLogFolderButton.Margin = new Padding(3, 3, 0, 3);
        browseLogFolderButton.Name = "browseLogFolderButton";
        browseLogFolderButton.Size = new Size(90, 27);
        browseLogFolderButton.TabIndex = 2;
        browseLogFolderButton.Text = "Browse...";
        browseLogFolderButton.UseVisualStyleBackColor = true;
        browseLogFolderButton.Click += browseLogFolderButton_Click;
        //
        // definitionFoldersLabel
        //
        definitionFoldersLabel.AutoSize = true;
        layoutPanel.SetColumnSpan(definitionFoldersLabel, 2);
        definitionFoldersLabel.Location = new Point(12, 63);
        definitionFoldersLabel.Name = "definitionFoldersLabel";
        definitionFoldersLabel.Padding = new Padding(0, 9, 0, 3);
        definitionFoldersLabel.Size = new Size(431, 27);
        definitionFoldersLabel.TabIndex = 3;
        definitionFoldersLabel.Text = "Look for logger.json in these folders, in order. The first one that has it is used:";
        //
        // definitionFoldersEditor
        //
        definitionFoldersEditor.AddDescription = "Pick a folder with logger.json in it";
        layoutPanel.SetColumnSpan(definitionFoldersEditor, 2);
        definitionFoldersEditor.Dock = DockStyle.Fill;
        definitionFoldersEditor.Location = new Point(12, 93);
        definitionFoldersEditor.Name = "definitionFoldersEditor";
        definitionFoldersEditor.Size = new Size(597, 137);
        definitionFoldersEditor.TabIndex = 4;
        //
        // pluginFoldersLabel
        //
        pluginFoldersLabel.AutoSize = true;
        layoutPanel.SetColumnSpan(pluginFoldersLabel, 2);
        pluginFoldersLabel.Location = new Point(12, 233);
        pluginFoldersLabel.Name = "pluginFoldersLabel";
        pluginFoldersLabel.Padding = new Padding(0, 9, 0, 3);
        pluginFoldersLabel.Size = new Size(428, 27);
        pluginFoldersLabel.TabIndex = 5;
        pluginFoldersLabel.Text = "Load the device plugins in all of these folders (from the next time SsmLogger starts):";
        //
        // pluginFoldersEditor
        //
        pluginFoldersEditor.AddDescription = "Pick a folder of device plugins";
        layoutPanel.SetColumnSpan(pluginFoldersEditor, 2);
        pluginFoldersEditor.Dock = DockStyle.Fill;
        pluginFoldersEditor.Location = new Point(12, 263);
        pluginFoldersEditor.Name = "pluginFoldersEditor";
        pluginFoldersEditor.Size = new Size(597, 137);
        pluginFoldersEditor.TabIndex = 6;
        //
        // settingsPathLabel
        //
        settingsPathLabel.AutoSize = true;
        layoutPanel.SetColumnSpan(settingsPathLabel, 2);
        settingsPathLabel.ForeColor = SystemColors.GrayText;
        settingsPathLabel.Location = new Point(12, 403);
        settingsPathLabel.Name = "settingsPathLabel";
        settingsPathLabel.Padding = new Padding(0, 6, 0, 0);
        settingsPathLabel.Size = new Size(65, 21);
        settingsPathLabel.TabIndex = 7;
        settingsPathLabel.Text = "Saved in ...";
        //
        // buttonPanel
        //
        buttonPanel.Anchor = AnchorStyles.Right;
        buttonPanel.AutoSize = true;
        layoutPanel.SetColumnSpan(buttonPanel, 2);
        buttonPanel.Controls.Add(cancelButton);
        buttonPanel.Controls.Add(okButton);
        buttonPanel.FlowDirection = FlowDirection.RightToLeft;
        buttonPanel.Location = new Point(419, 430);
        buttonPanel.Margin = new Padding(3, 6, 0, 0);
        buttonPanel.Name = "buttonPanel";
        buttonPanel.Size = new Size(192, 33);
        buttonPanel.TabIndex = 8;
        buttonPanel.WrapContents = false;
        //
        // cancelButton
        //
        cancelButton.DialogResult = DialogResult.Cancel;
        cancelButton.Location = new Point(99, 3);
        cancelButton.Margin = new Padding(3, 3, 0, 3);
        cancelButton.Name = "cancelButton";
        cancelButton.Size = new Size(90, 27);
        cancelButton.TabIndex = 1;
        cancelButton.Text = "Cancel";
        cancelButton.UseVisualStyleBackColor = true;
        //
        // okButton
        //
        okButton.Location = new Point(3, 3);
        okButton.Name = "okButton";
        okButton.Size = new Size(90, 27);
        okButton.TabIndex = 0;
        okButton.Text = "OK";
        okButton.UseVisualStyleBackColor = true;
        okButton.Click += okButton_Click;
        //
        // SettingsForm
        //
        AcceptButton = okButton;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        CancelButton = cancelButton;
        ClientSize = new Size(624, 520);
        Controls.Add(layoutPanel);
        MaximizeBox = false;
        MinimizeBox = false;
        MinimumSize = new Size(560, 540);
        Name = "SettingsForm";
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Text = "Settings";
        layoutPanel.ResumeLayout(false);
        layoutPanel.PerformLayout();
        buttonPanel.ResumeLayout(false);
        ResumeLayout(false);
    }

    #endregion

    private TableLayoutPanel layoutPanel;
    private Label logFolderLabel;
    private TextBox logFolderTextBox;
    private Button browseLogFolderButton;
    private Label definitionFoldersLabel;
    private FolderListEditor definitionFoldersEditor;
    private Label pluginFoldersLabel;
    private FolderListEditor pluginFoldersEditor;
    private Label settingsPathLabel;
    private FlowLayoutPanel buttonPanel;
    private Button cancelButton;
    private Button okButton;
}
