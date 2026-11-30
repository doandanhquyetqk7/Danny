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
    /// Tab "CAI MAY IN 1 CHAM" (ver5.7.122026) - phan 2: panel dieu khien.
    ///
    /// <para>Luoi 6 cot: [nhan] [gia tri] [nhan] [gia tri] [nhan] [gia tri].
    /// Moi hang cao 26 px - du cho TextBox (23 px) va Button (24 px) ma
    /// khong bi cat chu hay tran hang.</para>
    /// </summary>
    public partial class Form1
    {
        private Control BuildPrinterControlPanel()
        {
            var tbl = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 6,
                RowCount = 6,
                BackColor = Color.FromArgb(238, 243, 236),
                Padding = new Padding(8),
                Margin = Padding.Empty
            };
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));   // 0 - nhan
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));   // 1 - gia tri
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));   // 2 - nhan
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));   // 3 - gia tri
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));   // 4 - nhan
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));   // 5 - gia tri
            for (int i = 0; i < 5; i++)
                tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));   // hang ghi chu

            // --- Hang 0: tieu de ---
            var lblTitle = new Label
            {
                Text = "CAI MAY IN 1 CHAM  —  tu dong nhan dien, tai driver offline, sua loi chia se LAN",
                ForeColor = ClrDarkGreen,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false,
                Margin = Padding.Empty
            };
            tbl.Controls.Add(lblTitle, 0, 0);
            tbl.SetColumnSpan(lblTitle, 6);

            // --- Hang 1: 2 nut hanh dong ---
            btnPrintDetectUsb = MakeButton("NHAN DIEN MAY IN USB", 0, 0, 200, 24, ClrMidGreen);
            btnPrintDetectUsb.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnPrintDetectUsb.Click += async (s, e) => await DetectPrintersUsbAsync();
            btnPrintDetectUsb.Dock = DockStyle.Fill;
            btnPrintDetectUsb.Margin = new Padding(0, 1, 6, 1);
            tbl.Controls.Add(btnPrintDetectUsb, 1, 1);

            btnPrintDetectLan = MakeButton("QUET MANG LAN", 0, 0, 200, 24, ClrDarkGold);
            btnPrintDetectLan.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnPrintDetectLan.Click += async (s, e) => await DetectPrintersLanAsync();
            btnPrintDetectLan.Dock = DockStyle.Fill;
            btnPrintDetectLan.Margin = new Padding(0, 1, 0, 1);
            tbl.Controls.Add(btnPrintDetectLan, 2, 1);
            tbl.SetColumnSpan(btnPrintDetectLan, 4);

            // --- Hang 2: dai IP LAN + cong RAW ---
            tbl.Controls.Add(MakeLabel("Dai IP LAN:", 0, 7), 0, 2);

            txtPrintIpStart = MakeTextBox("", 0, 0, 120);
            txtPrintIpStart.Dock = DockStyle.Fill;
            txtPrintIpStart.Margin = new Padding(0, 1, 6, 1);
            tbl.Controls.Add(txtPrintIpStart, 1, 2);

            tbl.Controls.Add(MakeLabel("Den:", 0, 7), 2, 2);

            txtPrintIpEnd = MakeTextBox("", 0, 0, 120);
            txtPrintIpEnd.Dock = DockStyle.Fill;
            txtPrintIpEnd.Margin = new Padding(0, 1, 6, 1);
            tbl.Controls.Add(txtPrintIpEnd, 3, 2);

            tbl.Controls.Add(MakeLabel("Cong RAW:", 0, 7), 4, 2);

            txtPrintPort = MakeTextBox("9100", 0, 0, 60);
            txtPrintPort.Dock = DockStyle.Fill;
            txtPrintPort.Margin = new Padding(0, 1, 0, 1);
            tbl.Controls.Add(txtPrintPort, 5, 2);

            // --- Hang 3: may chu + tai khoai ---
            tbl.Controls.Add(MakeLabel("IP may chu:", 0, 7), 0, 3);

            txtPrintServerIp = MakeTextBox("", 0, 0, 120);
            txtPrintServerIp.Dock = DockStyle.Fill;
            txtPrintServerIp.Margin = new Padding(0, 1, 6, 1);
            tbl.Controls.Add(txtPrintServerIp, 1, 3);

            tbl.Controls.Add(MakeLabel("Tai khoai:", 0, 7), 2, 3);

            txtPrintUser = MakeTextBox("", 0, 0, 90);
            txtPrintUser.Dock = DockStyle.Fill;
            txtPrintUser.Margin = new Padding(0, 1, 6, 1);
            tbl.Controls.Add(txtPrintUser, 3, 3);

            tbl.Controls.Add(MakeLabel("Mat khau:", 0, 7), 4, 3);

            txtPrintPass = MakeTextBox("", 0, 0, 90);
            txtPrintPass.Dock = DockStyle.Fill;
            txtPrintPass.UseSystemPasswordChar = true;
            txtPrintPass.Margin = new Padding(0, 1, 0, 1);
            tbl.Controls.Add(txtPrintPass, 5, 3);

            // --- Hang 4: tuy chon ---
            chkPrintInsecure = new CheckBox
            {
                Text = "AllowInsecureGuestAuth (canh bao bao mat)",
                Checked = false,
                ForeColor = ClrText,
                Font = new Font("Segoe UI", 8.5f),
                Dock = DockStyle.Fill,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = Padding.Empty
            };
            tbl.Controls.Add(chkPrintInsecure, 0, 4);
            tbl.SetColumnSpan(chkPrintInsecure, 3);

            chkPrintRecursive = new CheckBox
            {
                Text = "Quet ca /16 (canh bao: rat cham)",
                Checked = false,
                ForeColor = ClrText,
                Font = new Font("Segoe UI", 8.5f),
                Dock = DockStyle.Fill,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = Padding.Empty
            };
            tbl.Controls.Add(chkPrintRecursive, 3, 4);
            tbl.SetColumnSpan(chkPrintRecursive, 3);

            // --- Hang 5: ghi chu ---
            var lblHint = new Label
            {
                Text = "USB: doc WMI (Win32_PnPEntity).  LAN: quet TCP 9100 + doc ten model qua SNMP v2c.  " +
                       "Kho driver offline: manifest.json + Drivers\\ (sua tay, khong can build lai).",
                ForeColor = Color.FromArgb(90, 98, 91),
                Font = new Font("Segoe UI", 8.5f),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false,
                Margin = new Padding(0, 4, 0, 0)
            };
            tbl.Controls.Add(lblHint, 0, 5);
            tbl.SetColumnSpan(lblHint, 6);

            // --- Tu dong dien dai IP theo subnet hien tai ---
            var (gs, ge) = PrinterDetector.GuessCurrentSubnet();
            txtPrintIpStart.Text = gs;
            txtPrintIpEnd.Text = ge;

            return tbl;
        }
    }
}
