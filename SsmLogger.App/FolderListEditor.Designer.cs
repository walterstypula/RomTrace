namespace SsmLogger.App;

partial class FolderListEditor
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

    #region Component Designer generated code

    /// <summary>
    ///  Required method for Designer support - do not modify
    ///  the contents of this method with the code editor.
    /// </summary>
    private void InitializeComponent()
    {
        folderList = new ListBox();
        buttonPanel = new FlowLayoutPanel();
        addButton = new Button();
        removeButton = new Button();
        moveUpButton = new Button();
        moveDownButton = new Button();
        buttonPanel.SuspendLayout();
        SuspendLayout();
        //
        // folderList
        //
        folderList.Dock = DockStyle.Fill;
        folderList.HorizontalScrollbar = true;
        folderList.IntegralHeight = false;
        folderList.Location = new Point(0, 0);
        folderList.Name = "folderList";
        folderList.Size = new Size(394, 120);
        folderList.TabIndex = 0;
        folderList.SelectedIndexChanged += folderList_SelectedIndexChanged;
        //
        // buttonPanel
        //
        buttonPanel.AutoSize = true;
        buttonPanel.Controls.Add(addButton);
        buttonPanel.Controls.Add(removeButton);
        buttonPanel.Controls.Add(moveUpButton);
        buttonPanel.Controls.Add(moveDownButton);
        buttonPanel.Dock = DockStyle.Right;
        buttonPanel.FlowDirection = FlowDirection.TopDown;
        buttonPanel.Location = new Point(394, 0);
        buttonPanel.Name = "buttonPanel";
        buttonPanel.Padding = new Padding(3, 0, 0, 0);
        buttonPanel.Size = new Size(96, 120);
        buttonPanel.TabIndex = 1;
        buttonPanel.WrapContents = false;
        //
        // addButton
        //
        addButton.Location = new Point(6, 0);
        addButton.Margin = new Padding(3, 0, 0, 3);
        addButton.Name = "addButton";
        addButton.Size = new Size(90, 27);
        addButton.TabIndex = 0;
        addButton.Text = "Add...";
        addButton.UseVisualStyleBackColor = true;
        addButton.Click += addButton_Click;
        //
        // removeButton
        //
        removeButton.Location = new Point(6, 30);
        removeButton.Margin = new Padding(3, 0, 0, 3);
        removeButton.Name = "removeButton";
        removeButton.Size = new Size(90, 27);
        removeButton.TabIndex = 1;
        removeButton.Text = "Remove";
        removeButton.UseVisualStyleBackColor = true;
        removeButton.Click += removeButton_Click;
        //
        // moveUpButton
        //
        moveUpButton.Location = new Point(6, 60);
        moveUpButton.Margin = new Padding(3, 0, 0, 3);
        moveUpButton.Name = "moveUpButton";
        moveUpButton.Size = new Size(90, 27);
        moveUpButton.TabIndex = 2;
        moveUpButton.Text = "Move up";
        moveUpButton.UseVisualStyleBackColor = true;
        moveUpButton.Click += moveUpButton_Click;
        //
        // moveDownButton
        //
        moveDownButton.Location = new Point(6, 90);
        moveDownButton.Margin = new Padding(3, 0, 0, 3);
        moveDownButton.Name = "moveDownButton";
        moveDownButton.Size = new Size(90, 27);
        moveDownButton.TabIndex = 3;
        moveDownButton.Text = "Move down";
        moveDownButton.UseVisualStyleBackColor = true;
        moveDownButton.Click += moveDownButton_Click;
        //
        // FolderListEditor
        //
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        Controls.Add(folderList);
        Controls.Add(buttonPanel);
        MinimumSize = new Size(0, 120);
        Name = "FolderListEditor";
        Size = new Size(490, 120);
        buttonPanel.ResumeLayout(false);
        ResumeLayout(false);
        PerformLayout();
    }

    #endregion

    private ListBox folderList;
    private FlowLayoutPanel buttonPanel;
    private Button addButton;
    private Button removeButton;
    private Button moveUpButton;
    private Button moveDownButton;
}
