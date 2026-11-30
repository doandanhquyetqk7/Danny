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
    /// Tab "CAI MAY IN 1 CHAM" (ver5.7.122026) - phan 4: xu ly su kien.
    /// </summary>
    public partial class Form1
    {
        private PrinterSetupService GetPrinterService()
        {
            printerSvc ??= new PrinterSetupService();
            return printerSvc;
        }

        // ==================================================================
        //  LOG
        // ==================================================================

        private enum PrintLogKind { Info, Success, Warn, Error, Step, Heading }

        private void PrintLog(string message, PrintLogKind kind = PrintLogKind.Info)
        {
            if (txtPrintLog == null) return;

            string stamp = DateTime.Now.ToString("HH:mm:ss");
            Color color = kind switch
            {
                PrintLogKind.Success => Color.FromArgb(120, 235, 130),
                PrintLogKind.Warn => Theme.LogAccent,
                PrintLogKind.Error => Color.FromArgb(255, 110, 110),
                PrintLogKind.Step => Color.FromArgb(130, 200, 255),
                PrintLogKind.Heading => Theme.LogAccent,
                _ => Theme.LogText
            };
            string prefix = kind switch
            {
                PrintLogKind.Success => "[ OK ] ",
                PrintLogKind.Warn => "[CANH BAO] ",
                PrintLogKind.Error => "[LOI]  ",
                PrintLogKind.Step => "[...]  ",
                PrintLogKind.Heading => "== ",
                _ => "     "
            };

            BeginInvokeSafe(() =>
            {
                if (txtPrintLog == null) return;
                txtPrintLog.SelectionStart = txtPrintLog.TextLength;
                txtPrintLog.SelectionLength = 0;
                txtPrintLog.SelectionColor = color;
                txtPrintLog.AppendText($"{prefix}{message}\r\n");
                txtPrintLog.SelectionColor = Theme.LogText;
                txtPrintLog.SelectionStart = txtPrintLog.TextLength;
                txtPrintLog.ScrollToCaret();
            });
        }

        private void PrintLogRaw(string message)
        {
            if (txtPrintLog == null) return;
            BeginInvokeSafe(() =>
            {
                if (txtPrintLog == null) return;
                txtPrintLog.SelectionStart = txtPrintLog.TextLength;
                txtPrintLog.SelectionLength = 0;
                txtPrintLog.SelectionColor = Theme.LogText;
                txtPrintLog.AppendText("     " + message + "\r\n");
                txtPrintLog.SelectionStart = txtPrintLog.TextLength;
                txtPrintLog.ScrollToCaret();
            });
        }

        // ==================================================================
        //  MODULE 1A: NHAN DIEN MAY IN USB
        // ==================================================================

        private async Task DetectPrintersUsbAsync()
        {
            var svc = GetPrinterService();
            PrintLog("=== NHAN DIEN MAY IN USB (WMI Win32_PnPEntity) ===", PrintLogKind.Heading);
            PrintLog("Dang truy van WMI...", PrintLogKind.Step);

            var devices = await Task.Run(() => svc.DetectUsb());

            BeginInvokeSafe(() =>
            {
                lstPrintDevices.BeginUpdate();
                lstPrintDevices.Items.Clear();

                foreach (var (dev, match) in devices)
                {
                    var it = new ListViewItem(dev.Connection);
                    it.SubItems.Add(dev.Model);
                    it.SubItems.Add(dev.IpAddress);
                    it.SubItems.Add(match?.Name ?? "");
                    it.SubItems.Add(dev.ErrorCode == 28 ? "CHUA CO DRIVER" : "Da co driver");
                    it.Tag = dev;

                    if (dev.ErrorCode == 28)
                        it.ForeColor = Color.FromArgb(180, 40, 40);
                    else
                        it.ForeColor = Color.FromArgb(20, 90, 45);

                    lstPrintDevices.Items.Add(it);
                }

                lstPrintDevices.EndUpdate();

                lblPrintSummary.Text = $"Tim thay {devices.Count} thiet bi in USB.";
                lblPrintSummary.ForeColor = ClrText;
            });

            if (devices.Count == 0)
            {
                PrintLog("Khong tim thay may in USB nao. Hay dung chuc nang \"Quet mang LAN\" cho may in mang.", PrintLogKind.Warn);
            }
            else
            {
                int matched = devices.Count(d => d.Match != null);
                PrintLog($"Tim thay {devices.Count} thiet bi, {matched} co driver trong kho offline.", PrintLogKind.Success);

                // Tu dong chon dong dau tien
                BeginInvokeSafe(() =>
                {
                    if (lstPrintDevices.Items.Count > 0)
                        lstPrintDevices.Items[0].Selected = true;
                });
            }
        }

        // ==================================================================
        //  MODULE 1B: QUET MANG LAN
        // ==================================================================

        private async Task DetectPrintersLanAsync()
        {
            var svc = GetPrinterService();

            string start = txtPrintIpStart.Text.Trim();
            string end = txtPrintIpEnd.Text.Trim();

            if (string.IsNullOrWhiteSpace(start) || string.IsNullOrWhiteSpace(end))
            {
                PrintLog("Vui long nhap dai IP LAN (VD: 192.168.1.1 - 192.168.1.254).", PrintLogKind.Error);
                return;
            }

            if (chkPrintRecursive.Checked)
            {
                // Quet /16 - canh bao cham
                try
                {
                    var parts = start.Split('.');
                    if (parts.Length == 4)
                    {
                        end = $"{parts[0]}.{parts[1]}.{parts[2]}.254";
                        start = $"{parts[0]}.{parts[1]}.{parts[2]}.1";
                        PrintLog("Che do quet ca /16 - se rat cham.", PrintLogKind.Warn);
                    }
                }
                catch { }
            }

            ctsPrint?.Cancel();
            ctsPrint = new CancellationTokenSource();

            PrintLog("=== QUET MANG LAN (TCP 9100 + SNMP v2c) ===", PrintLogKind.Heading);

            try
            {
                barPrint.Style = ProgressBarStyle.Marquee;
                barPrint.MarqueeAnimationSpeed = 30;

                int port = int.TryParse(txtPrintPort.Text.Trim(), out int p) && p > 0
                    ? p : PrinterDetector.RawPrintPort;

                var (devices, scan) = await svc.DetectLanAsync(start, end, port,
                    m => PrintLogRaw(m.Trim()), ctsPrint.Token);

                barPrint.Style = ProgressBarStyle.Continuous;
                barPrint.Value = 0;

                BeginInvokeSafe(() =>
                {
                    lstPrintDevices.BeginUpdate();
                    lstPrintDevices.Items.Clear();

                    foreach (var (dev, match) in devices)
                    {
                        var it = new ListViewItem(dev.Connection);
                        it.SubItems.Add(dev.Model);
                        it.SubItems.Add(dev.IpAddress);
                        it.SubItems.Add(match?.Name ?? "");
                        it.SubItems.Add("Chua kiem tra");
                        it.Tag = dev;
                        lstPrintDevices.Items.Add(it);
                    }

                    lstPrintDevices.EndUpdate();

                    lblPrintSummary.Text = $"Quet {scan.HostsScanned} host - tim thay {devices.Count} thiet bi in.";
                    lblPrintSummary.ForeColor = ClrText;
                });

                if (devices.Count == 0)
                {
                    PrintLog("Khong tim thay thiet bi in tren dai IP nay.", PrintLogKind.Warn);
                }
                else
                {
                    PrintLog($"Tim thay {devices.Count} thiet bi in (cong 9100 dang mo).", PrintLogKind.Success);
                    BeginInvokeSafe(() =>
                    {
                        if (lstPrintDevices.Items.Count > 0)
                            lstPrintDevices.Items[0].Selected = true;
                    });
                }
            }
            catch (OperationCanceledException)
            {
                PrintLog("Da huy quet.", PrintLogKind.Warn);
            }
            catch (Exception ex)
            {
                barPrint.Style = ProgressBarStyle.Continuous;
                PrintLog("Loi quet LAN: " + ex.Message, PrintLogKind.Error);
            }
        }

        // ==================================================================
        //  CHON THIET BI / DRIVER
        // ==================================================================

        private void OnPrintDeviceSelected()
        {
            if (lstPrintDevices.SelectedItems.Count == 0)
            {
                selectedPrintDevice = null;
                return;
            }

            selectedPrintDevice = lstPrintDevices.SelectedItems[0].Tag as PrinterDevice;

            // Tu dong chon driver phu hop trong bang kho driver
            if (selectedPrintDevice != null)
            {
                var svc = GetPrinterService();
                DriverManifestEntry? match = null;

                if (!string.IsNullOrWhiteSpace(selectedPrintDevice.HardwareId))
                    match = svc.Store.FindByHardwareId(selectedPrintDevice.HardwareId);
                if (match == null)
                    match = svc.Store.FindBySnmpDescription(selectedPrintDevice.Model);

                if (match != null)
                {
                    SelectDriverInList(match.Id);
                }
            }
        }

        private void OnPrintDriverSelected()
        {
            if (lstPrintDrivers.SelectedItems.Count == 0)
            {
                selectedPrintDriver = null;
                return;
            }
            selectedPrintDriver = lstPrintDrivers.SelectedItems[0].Tag as DriverManifestEntry;
        }

        private void SelectDriverInList(string driverId)
        {
            foreach (ListViewItem it in lstPrintDrivers.Items)
            {
                var e = it.Tag as DriverManifestEntry;
                if (e != null && string.Equals(e.Id, driverId, StringComparison.OrdinalIgnoreCase))
                {
                    it.Selected = true;
                    it.EnsureVisible();
                    lstPrintDrivers.Focus();
                    break;
                }
            }
        }

        // ==================================================================
        //  MODULE 2: CAI DRIVER
        // ==================================================================

        private async Task InstallPrintDriverAsync()
        {
            var svc = GetPrinterService();

            // --- Chon driver ---
            DriverManifestEntry? entry = selectedPrintDriver;
            if (entry == null)
            {
                PrintLog("Chua chon driver trong bang \"KHO DRIVER OFFLINE\".", PrintLogKind.Error);
                return;
            }

            // --- Thiet bi (tu chon neu co) ---
            PrinterDevice? dev = selectedPrintDevice;
            string? ip = null;
            if (dev != null && string.Equals(dev.Connection, "LAN", StringComparison.OrdinalIgnoreCase))
            {
                ip = dev.IpAddress;
            }
            else
            {
                // Cho nguoi dung nhap tay IP may in LAN
                var res = AskIpInput();
                if (res != null) ip = res;
            }

            ctsPrint?.Cancel();
            ctsPrint = new CancellationTokenSource();

            PrintLog($"=== CAI DRIVER: {entry.Name} ===", PrintLogKind.Heading);

            try
            {
                barPrint.Style = ProgressBarStyle.Marquee;
                barPrint.MarqueeAnimationSpeed = 30;

                var result = await Task.Run(() =>
                    svc.InstallFor(dev ?? new PrinterDevice { Model = entry.Name }, entry,
                        m => PrintLogRaw(m), ctsPrint.Token));

                barPrint.Style = ProgressBarStyle.Continuous;

                if (result.Success)
                {
                    PrintLog("THANH CONG: " + result.Message, PrintLogKind.Success);
                    foreach (string w in result.Warnings)
                        PrintLog(w, PrintLogKind.Warn);
                }
                else
                {
                    PrintLog("THAT BAI: " + result.Message, PrintLogKind.Error);
                    foreach (string e in result.Errors)
                        PrintLog(e, PrintLogKind.Error);
                }

                // Cap nhat trang thai driver sau khi cai
                BeginInvokeSafe(() => LoadPrintDrivers());
            }
            catch (OperationCanceledException)
            {
                barPrint.Style = ProgressBarStyle.Continuous;
                PrintLog("Da huy qua trinh cai dat.", PrintLogKind.Warn);
            }
            catch (Exception ex)
            {
                barPrint.Style = ProgressBarStyle.Continuous;
                PrintLog("Loi cai driver: " + ex.Message, PrintLogKind.Error);
            }
        }

        /// <summary>Hoi nguoi dung nhap IP may in LAN (neu khong co thiet bi duoc chon).</summary>
        private string? AskIpInput()
        {
            using var frm = new Form
            {
                Text = "Nhap dia chi IP may in LAN",
                Size = new Size(360, 165),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false,
                BackColor = Color.FromArgb(238, 243, 236),
                Font = new Font("Segoe UI", 9f)
            };

            var lbl = new Label
            {
                Text = "Dia chi IP may in LAN (de tao cong IP_<dia chi>):",
                Location = new Point(14, 18),
                AutoSize = true
            };
            var txt = new TextBox { Location = new Point(14, 44), Width = 320 };
            var btnOk = new Button
            {
                Text = "OK",
                Location = new Point(178, 105),
                Size = new Size(76, 30),
                BackColor = Color.FromArgb(34, 104, 62),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            var btnCancel = new Button
            {
                Text = "Huy",
                Location = new Point(258, 105),
                Size = new Size(76, 30),
                BackColor = Color.FromArgb(158, 22, 22),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };

            btnOk.Click += (s, e) => { frm.DialogResult = DialogResult.OK; frm.Close(); };
            btnCancel.Click += (s, e) => { frm.DialogResult = DialogResult.Cancel; frm.Close(); };
            frm.AcceptButton = btnOk;
            frm.CancelButton = btnCancel;

            frm.Controls.Add(lbl);
            frm.Controls.Add(txt);
            frm.Controls.Add(btnOk);
            frm.Controls.Add(btnCancel);

            return frm.ShowDialog() == DialogResult.OK ? txt.Text.Trim() : null;
        }

        // ==================================================================
        //  MODULE 3: SUA LOI LAN + ROLLBACK
        // ==================================================================

        private async Task FixLanSharingAsync()
        {
            var svc = GetPrinterService();

            if (MessageBox.Show(
                "Quy trinh sua loi chia se may in LAN se:\n\n" +
                "  0. Sao luu Registry vao Logs\\Backup_Registry_<timestamp>.reg\n" +
                "  1. Sua loi 0x0000011b (may chu chia se)\n" +
                "  2. Sua loi 0x00000709 / 0x00000040 (may khach)\n" +
                "  3. Bat lai dich vu Spooler / FDResPub + mo Firewall\n" +
                "  4. Khoi dong lai Print Spooler\n\n" +
                "Tiep tuc?",
                "Sua loi chia se may in LAN",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.OK)
            {
                PrintLog("Da huy thao tac sua loi LAN.", PrintLogKind.Info);
                return;
            }

            ctsPrint?.Cancel();
            ctsPrint = new CancellationTokenSource();

            PrintLog("=== SUA LOI CHIA SE MAY IN LAN ===", PrintLogKind.Heading);

            try
            {
                barPrint.Style = ProgressBarStyle.Marquee;
                barPrint.MarqueeAnimationSpeed = 30;

                string? serverIp = NullIfBlank(txtPrintServerIp.Text);
                string? user = NullIfBlank(txtPrintUser.Text);
                string? pass = NullIfBlank(txtPrintPass.Text);
                bool insecure = chkPrintInsecure.Checked;

                if (insecure)
                {
                    PrintLog("[CANH BAO BAO MAT] Bat AllowInsecureGuestAuth - chi bat tren mang noi bo tin cay.", PrintLogKind.Warn);
                }

                var result = await Task.Run(() =>
                    svc.FixLanSharing(serverIp, user, pass, insecure,
                        m => PrintLogRaw(m), ctsPrint.Token));

                barPrint.Style = ProgressBarStyle.Continuous;

                if (result.Success)
                {
                    PrintLog("THANH CONG: " + result.Message, PrintLogKind.Success);
                }
                else
                {
                    PrintLog("HOAN THANH NHUNG CO VAN DE: " + result.Message, PrintLogKind.Warn);
                }

                foreach (string w in result.Warnings)
                    PrintLog(w, PrintLogKind.Warn);
                foreach (string e in result.Errors)
                    PrintLog(e, PrintLogKind.Error);
            }
            catch (Exception ex)
            {
                barPrint.Style = ProgressBarStyle.Continuous;
                PrintLog("Loi sua loi LAN: " + ex.Message, PrintLogKind.Error);
            }
        }

        private async Task RollbackLanAsync()
        {
            var svc = GetPrinterService();
            var backups = svc.ListRegistryBackups();

            if (backups.Count == 0)
            {
                PrintLog("Khong tim thay file backup Registry nao trong thu muc Logs.", PrintLogKind.Error);
                return;
            }

            // Chon file backup moi nhat
            string? chosen = null;

            if (backups.Count == 1)
            {
                chosen = backups[0];
            }
            else
            {
                chosen = ShowBackupPicker(backups);
            }

            if (string.IsNullOrWhiteSpace(chosen)) return;

            if (MessageBox.Show(
                "Khoi phuc Registry tu file:\n\n" + chosen + "\n\n" +
                "Cac thay doi da sua loi se bi ghi de. Tie tuc?",
                "Khoi phuc cai dat goc (Rollback)",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.OK)
            {
                PrintLog("Da huy rollback.", PrintLogKind.Info);
                return;
            }

            PrintLog("=== KHÔI PHỤC CÀI ĐẶT GỐC (ROLLBACK) ===", PrintLogKind.Heading);

            try
            {
                var (ok, msg) = await Task.Run(() => svc.RollbackRegistry(chosen!, m => PrintLogRaw(m)));

                if (ok) PrintLog("THANH CONG: " + msg, PrintLogKind.Success);
                else PrintLog("THAT BAI: " + msg, PrintLogKind.Error);
            }
            catch (Exception ex)
            {
                PrintLog("Loi rollback: " + ex.Message, PrintLogKind.Error);
            }
        }

        /// <summary>Hien hop chon danh sach file backup Registry.</summary>
        private string? ShowBackupPicker(List<string> backups)
        {
            using var frm = new Form
            {
                Text = "Chon file backup Registry de khoi phuc",
                Size = new Size(660, 360),
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.FromArgb(238, 243, 236),
                Font = new Font("Segoe UI", 9f)
            };

            var lst = new ListBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9f),
                SelectionMode = SelectionMode.One
            };
            foreach (string b in backups)
                lst.Items.Add($"{File.GetLastWriteTime(b):yyyy-MM-dd HH:mm:ss}  —  {Path.GetFileName(b)}");

            lst.SelectedIndex = 0;

            var btnOk = new Button
            {
                Text = "Khoi phuc",
                Dock = DockStyle.Bottom,
                Height = 36,
                BackColor = Color.FromArgb(34, 104, 62),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            var btnCancel = new Button
            {
                Text = "Huy",
                Dock = DockStyle.Bottom,
                Height = 36,
                BackColor = Color.FromArgb(158, 22, 22),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };

            string? chosen = null;
            btnOk.Click += (s, e) =>
            {
                if (lst.SelectedIndex >= 0)
                {
                    chosen = backups[lst.SelectedIndex];
                    frm.DialogResult = DialogResult.OK;
                    frm.Close();
                }
            };
            btnCancel.Click += (s, e) => { frm.DialogResult = DialogResult.Cancel; frm.Close(); };
            frm.AcceptButton = btnOk;
            frm.CancelButton = btnCancel;

            var pnl = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
            pnl.Controls.Add(lst);
            frm.Controls.Add(pnl);
            frm.Controls.Add(btnOk);
            frm.Controls.Add(btnCancel);

            return frm.ShowDialog() == DialogResult.OK ? chosen : null;
        }

        // ==================================================================
        //  KIEM TRA TOAN VEN
        // ==================================================================

        private void VerifyPrintDrivers()
        {
            var svc = GetPrinterService();

            PrintLog("=== KIỂM TRA TOÀN VẸN KHO DRIVER (SHA-256) ===", PrintLogKind.Heading);

            var results = svc.VerifyAll();

            if (results.Count == 0)
            {
                PrintLog("manifest.json rong - chua co driver nao.", PrintLogKind.Warn);
                return;
            }

            int ok = 0, fail = 0, skip = 0, missing = 0;

            foreach (var r in results)
            {
                switch (r.Status)
                {
                    case IntegrityStatus.Ok:
                        ok++;
                        PrintLog($"{r.DriverId}: OK - {r.Message}", PrintLogKind.Success);
                        break;

                    case IntegrityStatus.NoHash:
                        skip++;
                        PrintLog($"{r.DriverId}: BO QUA (manifest chua khai bao sha256)", PrintLogKind.Warn);
                        break;

                    case IntegrityStatus.Missing:
                        missing++;
                        PrintLog($"{r.DriverId}: THIEU FILE DRIVER - can bo sung file .inf vao thu muc Drivers\\{r.DriverId}", PrintLogKind.Info);
                        break;

                    default:
                        fail++;
                        PrintLog($"{r.DriverId}: LOI - {r.Message}", PrintLogKind.Error);
                        break;
                }
            }

            PrintLog($"Ket qua: {ok} hash khop, {skip} bo qua, {missing} thieu file, {fail} sai hash.",
                fail > 0 ? PrintLogKind.Error : PrintLogKind.Success);

            BeginInvokeSafe(() =>
            {
                lblPrintSummary.Text = $"Kiem tra toan ven: {ok} OK / {skip} bo qua / {missing} thieu file / {fail} loi.";
                lblPrintSummary.ForeColor = fail > 0 ? Color.FromArgb(180, 40, 40) : ClrText;
            });
        }

        // ==================================================================
        //  MODULE 4: CAP NHAT KHO DRIVER
        // ==================================================================

        private async Task UpdatePrintRepositoryAsync()
        {
            var svc = GetPrinterService();

            if (MessageBox.Show(
                "Chuc nang nay TIM TAI driver moi tren Microsoft Update Catalog.\n\n" +
                "CHI CHAY TREN MAY KY THUAT CO INTERNET.\n" +
                "Tren may cach ly (air-gapped) se khong co tac dong.\n\n" +
                "Tieu trinh kiem duyet an toan (chu ky so .cat + quet Defender) se chay\n" +
                "TRUOC khi driver duoc dua vao kho.\n\n" +
                "Tiep tuc?",
                "Cap nhat kho driver",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.OK)
            {
                PrintLog("Da huy cap nhat kho driver.", PrintLogKind.Info);
                return;
            }

            ctsPrint?.Cancel();
            ctsPrint = new CancellationTokenSource();

            PrintLog("=== CẬP NHẬT KHO DRIVER OFFLINE ===", PrintLogKind.Heading);

            try
            {
                barPrint.Style = ProgressBarStyle.Marquee;
                barPrint.MarqueeAnimationSpeed = 30;

                var result = await svc.UpdateRepositoryAsync(m => PrintLogRaw(m.Trim()), ctsPrint.Token);

                barPrint.Style = ProgressBarStyle.Continuous;

                if (result.Success)
                {
                    PrintLog("THANH CONG: " + result.Message, PrintLogKind.Success);
                }
                else
                {
                    PrintLog("HOAN THANH NHUNG CO VAN DE: " + result.Message, PrintLogKind.Warn);
                }

                foreach (string e in result.Errors)
                    PrintLog(e, PrintLogKind.Error);
                foreach (string w in result.Warnings)
                    PrintLog(w, PrintLogKind.Warn);

                if (!string.IsNullOrWhiteSpace(result.DeltaPackage))
                {
                    PrintLog("Goi delta update da tao: " + result.DeltaPackage, PrintLogKind.Success);
                }

                BeginInvokeSafe(() => LoadPrintDrivers());
            }
            catch (OperationCanceledException)
            {
                barPrint.Style = ProgressBarStyle.Continuous;
                PrintLog("Da huy cap nhat.", PrintLogKind.Warn);
            }
            catch (Exception ex)
            {
                barPrint.Style = ProgressBarStyle.Continuous;
                PrintLog("Loi cap nhat kho driver: " + ex.Message, PrintLogKind.Error);
            }
        }

        // ==================================================================
        //  TIEN ICH
        // ==================================================================

        private static string? NullIfBlank(string s)
            => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        /// <summary>Tai danh sach driver tu manifest.json vao bang.</summary>
        private void LoadPrintDrivers()
        {
            if (lstPrintDrivers == null) return;

            var svc = GetPrinterService();

            lstPrintDrivers.BeginUpdate();
            lstPrintDrivers.Items.Clear();

            foreach (var (entry, infPath) in svc.Store.ListWithPaths())
            {
                bool infExists = File.Exists(infPath);

                var it = new ListViewItem(entry.Id);
                it.SubItems.Add(entry.Name);
                it.SubItems.Add(entry.Group);
                it.SubItems.Add(entry.Arch);
                it.SubItems.Add(string.IsNullOrWhiteSpace(entry.Sha256)
                    ? (infExists ? "Chua co hash" : "Thieu file INF")
                    : entry.Sha256.Substring(0, 8));
                it.Tag = entry;

                if (!infExists) it.ForeColor = Color.FromArgb(180, 40, 40);
                else if (string.IsNullOrWhiteSpace(entry.Sha256)) it.ForeColor = Color.FromArgb(160, 120, 20);
                else it.ForeColor = Color.FromArgb(20, 90, 45);

                lstPrintDrivers.Items.Add(it);
            }

            lstPrintDrivers.EndUpdate();
        }
    }
}
