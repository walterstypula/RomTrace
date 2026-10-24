namespace SsmLogger.App;

partial class MainForm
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
        DataGridViewCellStyle valueCellStyle = new DataGridViewCellStyle();
        topPanel = new FlowLayoutPanel();
        cableLabel = new Label();
        cableComboBox = new ComboBox();
        refreshButton = new Button();
        connectButton = new Button();
        ecuLabel = new Label();
        splitContainer = new SplitContainer();
        parametersGroupBox = new GroupBox();
        parameterList = new CheckedListBox();
        liveValuesGroupBox = new GroupBox();
        liveGrid = new DataGridView();
        parameterColumn = new DataGridViewTextBoxColumn();
        valueColumn = new DataGridViewTextBoxColumn();
        unitsColumn = new DataGridViewTextBoxColumn();
        bottomPanel = new FlowLayoutPanel();
        startButton = new Button();
        stopButton = new Button();
        logToFileCheckBox = new CheckBox();
        openLogFolderButton = new Button();
        statusStrip = new StatusStrip();
        statusLabel = new ToolStripStatusLabel();
        rateLabel = new ToolStripStatusLabel();
        topPanel.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)splitContainer).BeginInit();
        splitContainer.Panel1.SuspendLayout();
        splitContainer.Panel2.SuspendLayout();
        splitContainer.SuspendLayout();
        parametersGroupBox.SuspendLayout();
        liveValuesGroupBox.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)liveGrid).BeginInit();
        bottomPanel.SuspendLayout();
        statusStrip.SuspendLayout();
        SuspendLayout();
        //
        // topPanel
        //
        topPanel.AutoSize = true;
        topPanel.Controls.Add(cableLabel);
        topPanel.Controls.Add(cableComboBox);
        topPanel.Controls.Add(refreshButton);
        topPanel.Controls.Add(connectButton);
        topPanel.Controls.Add(ecuLabel);
        topPanel.Dock = DockStyle.Top;
        topPanel.Location = new Point(0, 0);
        topPanel.Name = "topPanel";
        topPanel.Padding = new Padding(6);
        topPanel.Size = new Size(984, 45);
        topPanel.TabIndex = 0;
        //
        // cableLabel
        //
        cableLabel.Anchor = AnchorStyles.Left;
        cableLabel.AutoSize = true;
        cableLabel.Location = new Point(9, 13);
        cableLabel.Name = "cableLabel";
        cableLabel.Size = new Size(38, 15);
        cableLabel.TabIndex = 0;
        cableLabel.Text = "Cable:";
        //
        // cableComboBox
        //
        cableComboBox.Anchor = AnchorStyles.Left;
        cableComboBox.DropDownStyle = ComboBoxStyle.DropDownList;
        cableComboBox.Location = new Point(79, 9);
        cableComboBox.Name = "cableComboBox";
        cableComboBox.Size = new Size(200, 23);
        cableComboBox.TabIndex = 1;
        //
        // refreshButton
        //
        refreshButton.AutoSize = true;
        refreshButton.Location = new Point(285, 9);
        refreshButton.Name = "refreshButton";
        refreshButton.Size = new Size(75, 27);
        refreshButton.TabIndex = 2;
        refreshButton.Text = "Refresh";
        refreshButton.UseVisualStyleBackColor = true;
        refreshButton.Click += refreshButton_Click;
        //
        // connectButton
        //
        connectButton.AutoSize = true;
        connectButton.Location = new Point(366, 9);
        connectButton.Name = "connectButton";
        connectButton.Size = new Size(75, 27);
        connectButton.TabIndex = 3;
        connectButton.Text = "Connect";
        connectButton.UseVisualStyleBackColor = true;
        connectButton.Click += connectButton_Click;
        //
        // ecuLabel
        //
        ecuLabel.Anchor = AnchorStyles.Left;
        ecuLabel.AutoSize = true;
        ecuLabel.Location = new Point(457, 15);
        ecuLabel.Margin = new Padding(13, 0, 3, 0);
        ecuLabel.Name = "ecuLabel";
        ecuLabel.Size = new Size(88, 15);
        ecuLabel.TabIndex = 4;
        ecuLabel.Text = "Not connected";
        //
        // splitContainer
        //
        splitContainer.Dock = DockStyle.Fill;
        splitContainer.Location = new Point(0, 45);
        splitContainer.Name = "splitContainer";
        //
        // splitContainer.Panel1
        //
        splitContainer.Panel1.Controls.Add(parametersGroupBox);
        splitContainer.Panel1.Padding = new Padding(6, 0, 0, 0);
        //
        // splitContainer.Panel2
        //
        splitContainer.Panel2.Controls.Add(liveValuesGroupBox);
        splitContainer.Panel2.Padding = new Padding(0, 0, 6, 0);
        splitContainer.Size = new Size(984, 452);
        splitContainer.SplitterDistance = 380;
        splitContainer.TabIndex = 1;
        //
        // parametersGroupBox
        //
        parametersGroupBox.Controls.Add(parameterList);
        parametersGroupBox.Dock = DockStyle.Fill;
        parametersGroupBox.Location = new Point(6, 0);
        parametersGroupBox.Name = "parametersGroupBox";
        parametersGroupBox.Size = new Size(374, 452);
        parametersGroupBox.TabIndex = 0;
        parametersGroupBox.TabStop = false;
        parametersGroupBox.Text = "Parameters";
        //
        // parameterList
        //
        parameterList.CheckOnClick = true;
        parameterList.Dock = DockStyle.Fill;
        parameterList.IntegralHeight = false;
        parameterList.Location = new Point(3, 19);
        parameterList.Name = "parameterList";
        parameterList.Size = new Size(368, 430);
        parameterList.TabIndex = 0;
        //
        // liveValuesGroupBox
        //
        liveValuesGroupBox.Controls.Add(liveGrid);
        liveValuesGroupBox.Dock = DockStyle.Fill;
        liveValuesGroupBox.Location = new Point(0, 0);
        liveValuesGroupBox.Name = "liveValuesGroupBox";
        liveValuesGroupBox.Size = new Size(594, 452);
        liveValuesGroupBox.TabIndex = 0;
        liveValuesGroupBox.TabStop = false;
        liveValuesGroupBox.Text = "Live values";
        //
        // liveGrid
        //
        liveGrid.AllowUserToAddRows = false;
        liveGrid.AllowUserToDeleteRows = false;
        liveGrid.AllowUserToResizeRows = false;
        liveGrid.BackgroundColor = SystemColors.Window;
        liveGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        liveGrid.Columns.AddRange(new DataGridViewColumn[] { parameterColumn, valueColumn, unitsColumn });
        liveGrid.Dock = DockStyle.Fill;
        liveGrid.Location = new Point(3, 19);
        liveGrid.Name = "liveGrid";
        liveGrid.ReadOnly = true;
        liveGrid.RowHeadersVisible = false;
        liveGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        liveGrid.Size = new Size(588, 430);
        liveGrid.TabIndex = 0;
        //
        // parameterColumn
        //
        parameterColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        parameterColumn.HeaderText = "Parameter";
        parameterColumn.Name = "parameterColumn";
        parameterColumn.ReadOnly = true;
        //
        // valueColumn
        //
        valueCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        valueCellStyle.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        valueColumn.DefaultCellStyle = valueCellStyle;
        valueColumn.HeaderText = "Value";
        valueColumn.Name = "valueColumn";
        valueColumn.ReadOnly = true;
        valueColumn.Width = 110;
        //
        // unitsColumn
        //
        unitsColumn.HeaderText = "Units";
        unitsColumn.Name = "unitsColumn";
        unitsColumn.ReadOnly = true;
        unitsColumn.Width = 110;
        //
        // bottomPanel
        //
        bottomPanel.AutoSize = true;
        bottomPanel.Controls.Add(startButton);
        bottomPanel.Controls.Add(stopButton);
        bottomPanel.Controls.Add(logToFileCheckBox);
        bottomPanel.Controls.Add(openLogFolderButton);
        bottomPanel.Dock = DockStyle.Bottom;
        bottomPanel.Location = new Point(0, 497);
        bottomPanel.Name = "bottomPanel";
        bottomPanel.Padding = new Padding(6);
        bottomPanel.Size = new Size(984, 42);
        bottomPanel.TabIndex = 2;
        //
        // startButton
        //
        startButton.AutoSize = true;
        startButton.Location = new Point(9, 9);
        startButton.Name = "startButton";
        startButton.Size = new Size(100, 27);
        startButton.TabIndex = 0;
        startButton.Text = "Start";
        startButton.UseVisualStyleBackColor = true;
        startButton.Click += startButton_Click;
        //
        // stopButton
        //
        stopButton.AutoSize = true;
        stopButton.Location = new Point(115, 9);
        stopButton.Name = "stopButton";
        stopButton.Size = new Size(100, 27);
        stopButton.TabIndex = 1;
        stopButton.Text = "Stop";
        stopButton.UseVisualStyleBackColor = true;
        stopButton.Click += stopButton_Click;
        //
        // logToFileCheckBox
        //
        logToFileCheckBox.Anchor = AnchorStyles.Left;
        logToFileCheckBox.AutoSize = true;
        logToFileCheckBox.Location = new Point(231, 13);
        logToFileCheckBox.Margin = new Padding(13, 3, 13, 3);
        logToFileCheckBox.Name = "logToFileCheckBox";
        logToFileCheckBox.Size = new Size(108, 19);
        logToFileCheckBox.TabIndex = 2;
        logToFileCheckBox.Text = "Log to CSV file";
        logToFileCheckBox.UseVisualStyleBackColor = true;
        logToFileCheckBox.CheckedChanged += logToFileCheckBox_CheckedChanged;
        //
        // openLogFolderButton
        //
        openLogFolderButton.AutoSize = true;
        openLogFolderButton.Location = new Point(355, 9);
        openLogFolderButton.Name = "openLogFolderButton";
        openLogFolderButton.Size = new Size(110, 27);
        openLogFolderButton.TabIndex = 3;
        openLogFolderButton.Text = "Open log folder";
        openLogFolderButton.UseVisualStyleBackColor = true;
        openLogFolderButton.Click += openLogFolderButton_Click;
        //
        // statusStrip
        //
        statusStrip.Items.AddRange(new ToolStripItem[] { statusLabel, rateLabel });
        statusStrip.Location = new Point(0, 539);
        statusStrip.Name = "statusStrip";
        statusStrip.Size = new Size(984, 22);
        statusStrip.TabIndex = 3;
        //
        // statusLabel
        //
        statusLabel.Name = "statusLabel";
        statusLabel.Size = new Size(856, 17);
        statusLabel.Spring = true;
        statusLabel.Text = "Pick your cable (or the simulator) and click Connect.";
        statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        //
        // rateLabel
        //
        rateLabel.Name = "rateLabel";
        rateLabel.Size = new Size(113, 17);
        rateLabel.Text = "";
        //
        // MainForm
        //
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(984, 561);
        Controls.Add(splitContainer);
        Controls.Add(bottomPanel);
        Controls.Add(topPanel);
        Controls.Add(statusStrip);
        MinimumSize = new Size(640, 400);
        Name = "MainForm";
        StartPosition = FormStartPosition.CenterScreen;
        Text = "SSM Logger";
        FormClosing += MainForm_FormClosing;
        topPanel.ResumeLayout(false);
        topPanel.PerformLayout();
        splitContainer.Panel1.ResumeLayout(false);
        splitContainer.Panel2.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)splitContainer).EndInit();
        splitContainer.ResumeLayout(false);
        parametersGroupBox.ResumeLayout(false);
        liveValuesGroupBox.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)liveGrid).EndInit();
        bottomPanel.ResumeLayout(false);
        bottomPanel.PerformLayout();
        statusStrip.ResumeLayout(false);
        statusStrip.PerformLayout();
        ResumeLayout(false);
        PerformLayout();
    }

    #endregion

    private FlowLayoutPanel topPanel;
    private Label cableLabel;
    private ComboBox cableComboBox;
    private Button refreshButton;
    private Button connectButton;
    private Label ecuLabel;
    private SplitContainer splitContainer;
    private GroupBox parametersGroupBox;
    private CheckedListBox parameterList;
    private GroupBox liveValuesGroupBox;
    private DataGridView liveGrid;
    private DataGridViewTextBoxColumn parameterColumn;
    private DataGridViewTextBoxColumn valueColumn;
    private DataGridViewTextBoxColumn unitsColumn;
    private FlowLayoutPanel bottomPanel;
    private Button startButton;
    private Button stopButton;
    private CheckBox logToFileCheckBox;
    private Button openLogFolderButton;
    private StatusStrip statusStrip;
    private ToolStripStatusLabel statusLabel;
    private ToolStripStatusLabel rateLabel;
}
