using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NetSecTool
{
    /// <summary>
    /// Tab "CAI MAY IN 1 CHAM" (ver5.7.122026).
    ///
    /// <para>Gop rieng mot file de Form1.cs (da ~3.400 dong) khong phinh them.
    /// Cung namespace, cung partial class nen cac helper (MakeButton, MakeLabel,
    /// BeginInvokeSafe...) dung chung duoc.</para>
    ///
    /// <para>Bao gom 4 module theo dac ta:
    ///   • Module 1 - Tu dong nhan dien thiet bi (USB qua WMI, LAN qua TCP 9100 + SNMP)
    ///   • Module 2 - Cai dat driver tu dong (silent, co kiem tra toan ven SHA-256)
    ///   • Module 3 - Sua loi chia se may in LAN 1-cham + Rollback Registry
    ///   • Module 4 - Cap nhat kho driver offline (chi tren may co Internet)</para>
    /// </summary>
    public partial class Form1
    {
        // --- Control cua tab CAI MAY IN 1 CHAM ---
        private CheckBox chkPrintRecursive = null!;
        private TextBox txtPrintIpStart = null!, txtPrintIpEnd = null!, txtPrintPort = null!;
        private TextBox txtPrintServerIp = null!, txtPrintUser = null!, txtPrintPass = null!;
        private CheckBox chkPrintInsecure = null!;
        private Label lblPrintSummary = null!;
        private ListView lstPrintDevices = null!;
        private ListView lstPrintDrivers = null!;
        private RichTextBox txtPrintLog = null!;
        private ProgressBar barPrint = null!;
        private Button btnPrintDetectUsb = null!, btnPrintDetectLan = null!;
        private Button btnPrintInstall = null!, btnPrintFixLan = null!, btnPrintRollback = null!;
        private Button btnPrintUpdateRepo = null!, btnPrintVerify = null!;
        private CancellationTokenSource? ctsPrint;
        private PrinterSetupService? printerSvc;

        /// <summary>Thiet bi in dang duoc chon trong bang (dung khi bam "Cai driver").</summary>
        private PrinterDevice? selectedPrintDevice;

        /// <summary>Driver dang duoc chon trong bang kho driver.</summary>
        private DriverManifestEntry? selectedPrintDriver;

        private void BuildPrinterTab(TabPage tab)
        {
            // 6 hang: dieu khien / tom tat / progress / 2 bang / log / nut
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 170));  // 0 - dieu khien
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));   // 1 - tom tat
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));   // 2 - progress
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));   // 3 - bang (thiet bi + kho driver)
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));   // 4 - log
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));   // 5 - nut
            tab.Controls.Add(layout);

            layout.Controls.Add(BuildPrinterControlPanel(), 0, 0);

            lblPrintSummary = new Label
            {
                Text = "Chua quet. Bam \"Nhan dien may in USB\" hoac \"Quet mang LAN\" de bat dau.",
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(240, 243, 238),
                ForeColor = ClrMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 0, 0),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 2, 0, 2)
            };
            layout.Controls.Add(lblPrintSummary, 0, 1);

            barPrint = new ProgressBar
            {
                Dock = DockStyle.Fill,
                Style = ProgressBarStyle.Continuous,
                ForeColor = ClrMidGreen,
                Margin = Padding.Empty
            };
            layout.Controls.Add(barPrint, 0, 2);

            layout.Controls.Add(BuildPrintTablesPanel(), 0, 3);
            layout.Controls.Add(BuildPrintLogPanel(), 0, 4);
            layout.Controls.Add(BuildPrintBottomPanel(), 0, 5);
        }
    }
}
