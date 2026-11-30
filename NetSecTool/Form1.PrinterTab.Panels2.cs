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
    /// Tab "CAI MAY IN 1 CHAM" (ver5.7.122026) - phan 3: bang ket qua + log + nut.
    /// </summary>
    public partial class Form1
    {
        /// <summary>Hai bang: thiet bi da nhan dien (trai) + kho driver (phai).</summary>
        private Control BuildPrintTablesPanel()
        {
            var split = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            split.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // --- Hang 0: tieu de 2 bang ---
            var lblDevTitle = new Label
            {
                Text = "THIET BI IN DA NHAN DIEN",
                ForeColor = ClrDarkGreen,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false,
                Margin = new Padding(0, 0, 0, 2)
            };
            split.Controls.Add(lblDevTitle, 0, 0);

            var lblDrvTitle = new Label
            {
                Text = "KHO DRIVER OFFLINE (manifest.json)",
                ForeColor = ClrDarkGreen,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false,
                Margin = new Padding(8, 0, 0, 2)
            };
            split.Controls.Add(lblDrvTitle, 1, 0);

            // --- Bang thiet bi ---
            lstPrintDevices = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                MultiSelect = false,
                BackColor = Color.White,
                Font = new Font("Consolas", 8.5f),
                Margin = Padding.Empty
            };
            lstPrintDevices.Columns.Add("Loai", 52);
            lstPrintDevices.Columns.Add("Ten / Model", 230);
            lstPrintDevices.Columns.Add("IP", 110);
            lstPrintDevices.Columns.Add("Driver phu hop", 150);
            lstPrintDevices.Columns.Add("Trang thai", 110);
            lstPrintDevices.SelectedIndexChanged += (s, e) => OnPrintDeviceSelected();
            split.Controls.Add(lstPrintDevices, 0, 1);

            // --- Bang kho driver ---
            lstPrintDrivers = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                MultiSelect = false,
                BackColor = Color.White,
                Font = new Font("Consolas", 8.5f),
                Margin = new Padding(8, 0, 0, 0)
            };
            lstPrintDrivers.Columns.Add("ID", 130);
            lstPrintDrivers.Columns.Add("Ten driver", 150);
            lstPrintDrivers.Columns.Add("Nhom", 100);
            lstPrintDrivers.Columns.Add("Kien truc", 62);
            lstPrintDrivers.Columns.Add("SHA-256", 90);
            lstPrintDrivers.SelectedIndexChanged += (s, e) => OnPrintDriverSelected();
            split.Controls.Add(lstPrintDrivers, 1, 1);

            return split;
        }

        /// <summary>Panel log (terminal) cua tab may in.</summary>
        private Control BuildPrintLogPanel()
        {
            var pnl = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.LogBg,
                Margin = new Padding(0, 4, 0, 0),
                Padding = Padding.Empty
            };

            txtPrintLog = new RichTextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = RichTextBoxScrollBars.Both,
                BackColor = Theme.LogBg,
                ForeColor = Theme.LogText,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 8.5f),
                WordWrap = false,
                Margin = Padding.Empty
            };
            pnl.Controls.Add(txtPrintLog);

            return pnl;
        }

        /// <summary>Hang nut cuoi tab may in.</summary>
        private Control BuildPrintBottomPanel()
        {
            var tbl = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 6,
                RowCount = 1,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            btnPrintInstall = MakeButton("CAI DRIVER (1 CHAM)", 0, 0, 170, 30, ClrRed);
            btnPrintInstall.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnPrintInstall.Click += async (s, e) => await InstallPrintDriverAsync();
            btnPrintInstall.Dock = DockStyle.Fill;
            btnPrintInstall.Margin = new Padding(0, 6, 6, 6);
            tbl.Controls.Add(btnPrintInstall, 0, 0);

            btnPrintFixLan = MakeButton("SUA LOI CHIA SE LAN", 0, 0, 170, 30, ClrMidGreen);
            btnPrintFixLan.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnPrintFixLan.Click += async (s, e) => await FixLanSharingAsync();
            btnPrintFixLan.Dock = DockStyle.Fill;
            btnPrintFixLan.Margin = new Padding(0, 6, 6, 6);
            tbl.Controls.Add(btnPrintFixLan, 1, 0);

            btnPrintRollback = MakeButton("KHÔI PHỤC (ROLLBACK)", 0, 0, 190, 30, ClrDarkGold);
            btnPrintRollback.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnPrintRollback.Click += async (s, e) => await RollbackLanAsync();
            btnPrintRollback.Dock = DockStyle.Fill;
            btnPrintRollback.Margin = new Padding(0, 6, 6, 6);
            tbl.Controls.Add(btnPrintRollback, 2, 0);

            btnPrintVerify = MakeButton("KIỂM TRA TOÀN VẸN", 0, 0, 165, 30, ClrMidGreen);
            btnPrintVerify.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnPrintVerify.Click += (s, e) => VerifyPrintDrivers();
            btnPrintVerify.Dock = DockStyle.Fill;
            btnPrintVerify.Margin = new Padding(0, 6, 6, 6);
            tbl.Controls.Add(btnPrintVerify, 3, 0);

            btnPrintUpdateRepo = MakeButton("CẬP NHẬT KHO DRIVER", 0, 0, 200, 30, ClrRed);
            btnPrintUpdateRepo.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnPrintUpdateRepo.Click += async (s, e) => await UpdatePrintRepositoryAsync();
            btnPrintUpdateRepo.Dock = DockStyle.Fill;
            btnPrintUpdateRepo.Margin = new Padding(0, 6, 6, 6);
            tbl.Controls.Add(btnPrintUpdateRepo, 4, 0);

            var lblHint2 = new Label
            {
                Text = "Kho driver offline: manifest.json + watchlist.json — sua tay, khong can build lai. " +
                       "Cap nhat kho chi chay tren may co Internet.",
                ForeColor = ClrMuted,
                Font = new Font("Segoe UI", 8.5f),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false,
                Margin = Padding.Empty
            };
            tbl.Controls.Add(lblHint2, 5, 0);

            return tbl;
        }
    }
}
