using System;
using System.Net;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace SocketTest
{
    public partial class MainForm : Form
    {
        readonly bool serverMode = false;
        TcpListener listener;
        TcpClient pending;
        Session current;
        int generation;
        bool running;
        public MainForm()
        {
            InitializeComponent();
            encoding.SelectedIndex = 0;
            tx.Text = XmlText.Format(tx.Text, true);
            savedText = tx.Text;
            if (System.ComponentModel.LicenseManager.UsageMode != System.ComponentModel.LicenseUsageMode.Designtime)
            {
                try
                {
                    LoadMessages(null);
                    LoadOptions();
                }
                catch (Exception ex)
                {
                    Report(ex.Message);
                }
            }
        }
        // 버튼 이벤트는 디자이너에서 연결한다. 예외는 로그에 표시한다.
        async void StartClick(object sender, EventArgs e)
        {
            try
            {
                await Start();
            }
            catch (Exception ex)
            {
                Report(ex.Message);
            }
        }
        void StopClick(object sender, EventArgs e)
        {
            Stop();
        }
        void DisconnectClick(object sender, EventArgs e)
        {
            if (current != null)
            {
                current.Dispose();
            }
        }
        async void SendClick(object sender, EventArgs e)
        {
            try
            {
                await ManualSend();
            }
            catch (Exception ex)
            {
                Report(ex.Message);
            }
        }
        void ClearClick(object sender, EventArgs e)
        {
            log.Clear();
        }
        void ClosingForm(object sender, FormClosingEventArgs e)
        {
            if (!CanDiscard())
            {
                e.Cancel = true;
                return;
            }
            Stop();
        }
        void Report(string s)
        {
            if (IsDisposed || Disposing || !IsHandleCreated)
            {
                return;
            }
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<string>(Report), s);
                }
                catch (InvalidOperationException)
                {
                }
                return;
            }
            if (log.TextLength > 200000)
            {
                log.Clear();
            }
            log.AppendText(DateTime.Now.ToString("HH:mm:ss.fff")+" "+s+Environment.NewLine);
        }
        // UI 스레드에서만 연결 상태를 변경한다. 세대 번호로 이전 연결 작업을 무효화한다.
        async Task Start()
        {
            if (running)
            {
                return;
            }
            var address = IPAddress.Parse(ip.Text);
            int p = int.Parse(port.Text);
            if (p < 1 || p > 65535)
            {
                throw new ArgumentException("Invalid port");
            }
            int delay = serverMode?5000:int.Parse(retry.Text);
            if (delay < 100)
            {
                throw new ArgumentException("Retry >= 100 ms");
            }
            var enc = Encoding.GetEncoding(encoding.SelectedIndex == 0?949:65001, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            TcpListener local = null;
            if (serverMode)
            {
                local = new TcpListener(address, p);
                local.Start();
                listener = local;
            }
            running = true;
            int g = ++generation;
            ip.Enabled = port.Enabled = encoding.Enabled = false;
            try
            {
                while (running && g == generation)
                {
                    TcpClient c = null;
                    Session session = null;
                    try
                    {
                        status.Text = serverMode?"Listening":"Connecting";
                        if (serverMode)
                        {
                            c = await local.AcceptTcpClientAsync();
                        }
                        else
                        {
                            c = new TcpClient();
                            pending = c;
                            var connect = c.ConnectAsync(address, p);
                            if (await Task.WhenAny(connect, Task.Delay(5000)) != connect)
                            {
                                c.Close();
                                try
                                {
                                    await connect;
                                }
                                catch
                                {
                                }
                                throw new TimeoutException("Connect timeout");
                            }
                            await connect;
                        }
                        if (g != generation)
                        {
                            break;
                        }
                        pending = null;
                        session = new Session(c, enc);
                        current = session;
                        requests.Clear();
                        status.Text = "Connected";
                        Report("Connected "+c.Client.RemoteEndPoint);
                        await session.ReadAsync(Receive, Report);
                    }
                    catch (Exception ex)
                    {
                        if (g == generation)
                        {
                            Report(ex.Message);
                        }
                    }
                    finally
                    {
                        if (session != null)
                        {
                            session.Dispose();
                        }
                        if (c != null)
                        {
                            c.Close();
                        }
                        if (g == generation)
                        {
                            pending = null;
                            current = null;
                            Report("Disconnected");
                        }
                    }
                    if (g != generation)
                    {
                        break;
                    }
                    if (!serverMode)
                    {
                        if (!reconnect.Checked)
                        {
                            break;
                        }
                        status.Text = "Retry waiting";
                        await Task.Delay(delay);
                    }
                }
            }
            finally
            {
                if (g == generation)
                {
                    Stop();
                }
            }
        }
        // 수신 당시의 Session을 응답 대상으로 고정하여 새 연결에 잘못 보내지 않는다.
        Task Receive(Session session, string xml)
        {
            var done = new TaskCompletionSource<bool>();
            try
            {
                BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        if (current == session)
                        {
                            rx.Text = XmlText.Format(xml, true);
                            receivedCommand.Text = XmlText.Describe(xml);
                            Report("RECV:" + Environment.NewLine + rx.Text);
                            await HandleRequest(session, xml);
                        }
                        done.TrySetResult(true);
                    }
                    catch (Exception ex)
                    {
                        done.TrySetException(ex);
                    }
                }));
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
            return done.Task;
        }
        async Task Send(Session session, string xml, string label = "SEND")
        {
            if (session == null)
            {
                throw new InvalidOperationException("No connection");
            }
            string wireXml = singleLine.Checked ? XmlText.Format(xml, false) : xml;
            await session.SendAsync(wireXml);
            Report(label + ":" + Environment.NewLine + XmlText.Format(wireXml, true));
        }
        // 입력 중 커서 이동을 피하기 위해 붙여넣기 완료 또는 포커스 이탈 시 정렬한다.
        void TxLeave(object sender, EventArgs e)
        {
            FormatInput();
        }
        void TxKeyDown(object sender, KeyEventArgs e)
        {
            if ((e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert))
            {
                BeginInvoke(new Action(FormatInput));
            }
        }
        void FormatInput()
        {
            string formatted = XmlText.Format(tx.Text, true);
            if (formatted != tx.Text)
            {
                tx.Text = formatted;
            }
        }
        // 실행 파일 옆에 역할별 XML 템플릿을 저장한다.
        private string MessageFolder
        {
            get { return Path.Combine(Application.StartupPath, "Messages", serverMode ? "Server" : "Client"); }
        }

        private string selectedFile;
        private string savedText = "";
        private bool loadingList;

        // Sort numeric sections by value rather than alphabetically.
        private static int CompareFileNames(string left, string right)
        {
            var a = System.Text.RegularExpressions.Regex.Split(Path.GetFileName(left), "([0-9]+)");
            var b = System.Text.RegularExpressions.Regex.Split(Path.GetFileName(right), "([0-9]+)");
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                long x, y;
                int result = long.TryParse(a[i], out x) && long.TryParse(b[i], out y)
                    ? x.CompareTo(y) : StringComparer.OrdinalIgnoreCase.Compare(a[i], b[i]);
                if (result != 0)
                {
                    return result;
                }
            }
            return a.Length.CompareTo(b.Length);
        }

        private void LoadMessages(string selectName)
        {
            Directory.CreateDirectory(MessageFolder);
            loadingList = true;
            try
            {
                commands.Items.Clear();
                string[] files = Directory.GetFiles(MessageFolder, "*.xml");
                Array.Sort(files, CompareFileNames);
                foreach (string file in files)
                {
                    commands.Items.Add(Path.GetFileNameWithoutExtension(file));
                }
                commands.SelectedIndex = selectName == null ? -1 : commands.FindStringExact(selectName);
            }
            finally
            {
                loadingList = false;
            }
        }

        // 저장하지 않은 편집 내용을 실수로 잃지 않도록 확인한다.
        private bool CanDiscard()
        {
            return tx.Text == savedText || MessageBox.Show(this,
                "저장하지 않은 변경 내용을 버리시겠습니까?", "XML",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        private void CommandChanged(object sender, EventArgs e)
        {
            if (loadingList || commands.SelectedItem == null)
            {
                return;
            }
            string name = commands.SelectedItem.ToString();
            try
            {
                if (!CanDiscard())
                {
                    LoadMessages(selectedFile == null ? null : Path.GetFileNameWithoutExtension(selectedFile));
                    return;
                }
                string file = Path.Combine(MessageFolder, name + ".xml");
                string content = File.ReadAllText(file, Encoding.UTF8);
                tx.Text = XmlText.Format(content, true);
                selectedFile = file;
                savedText = tx.Text;
            }
            catch (Exception ex)
            {
                Report(ex.Message);
                LoadMessages(selectedFile == null ? null : Path.GetFileNameWithoutExtension(selectedFile));
            }
        }

        private void NewClick(object sender, EventArgs e)
        {
            if (!CanDiscard())
            {
                return;
            }
            selectedFile = null;
            loadingList = true;
            commands.SelectedIndex = -1;
            loadingList = false;
            tx.Clear();
            savedText = tx.Text;
            tx.Focus();
        }

        private void SaveClick(object sender, EventArgs e)
        {
            SaveMessage(false);
        }

        private void SaveAsClick(object sender, EventArgs e)
        {
            SaveMessage(true);
        }

        private void SaveMessage(bool saveAs)
        {
            try
            {
                Directory.CreateDirectory(MessageFolder);
                string file = selectedFile;
                if (saveAs || file == null)
                {
                    using (var dialog = new SaveFileDialog())
                    {
                        dialog.InitialDirectory = MessageFolder;
                        dialog.Filter = "XML files (*.xml)|*.xml";
                        dialog.DefaultExt = "xml";
                        dialog.AddExtension = true;
                        dialog.OverwritePrompt = true;
                        dialog.FileName = file == null ? "Message.xml" : Path.GetFileName(file);
                        if (dialog.ShowDialog(this) != DialogResult.OK)
                        {
                            return;
                        }
                        file = Path.GetFullPath(dialog.FileName);
                        if (!string.Equals(Path.GetDirectoryName(file), MessageFolder, StringComparison.OrdinalIgnoreCase) || 
                            !string.Equals(Path.GetExtension(file), ".xml", StringComparison.OrdinalIgnoreCase))
                        {
                            MessageBox.Show(this, "Messages 폴더 안에 XML 파일로 저장해 주세요.");
                            return;
                        }
                    }
                }
                // 템플릿은 UTF-8로 저장하며 송신 인코딩과는 별개다.
                File.WriteAllText(file, tx.Text, new UTF8Encoding(true));
                selectedFile = file;
                savedText = tx.Text;
                LoadMessages(Path.GetFileNameWithoutExtension(file));
                Report("Saved: " + Path.GetFileName(file));
            }
            catch (Exception ex)
            {
                Report(ex.Message);
            }
        }

        private void DeleteClick(object sender, EventArgs e)
        {
            if (selectedFile == null)
            {
                return;
            }
            if (MessageBox.Show(this, Path.GetFileName(selectedFile) + " 파일을 삭제하시겠습니까?",
                "Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }
            try
            {
                File.Delete(selectedFile);
                selectedFile = null;
                tx.Clear();
                savedText = tx.Text;
                LoadMessages(null);
            }
            catch (Exception ex)
            {
                Report(ex.Message);
            }
        }

        private void RefreshClick(object sender, EventArgs e)
        {
            try
            {
                LoadMessages(selectedFile == null ? null : Path.GetFileNameWithoutExtension(selectedFile));
            }
            catch (Exception ex)
            {
                Report(ex.Message);
            }
        }

        private void FolderClick(object sender, EventArgs e)
        {
            try
            {
                Directory.CreateDirectory(MessageFolder);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + MessageFolder + "\"");
            }
            catch (Exception ex)
            {
                Report(ex.Message);
            }
        }

        // 수신 요청별 ID를 보관한다. 연결이 바뀌면 이전 요청은 폐기한다.
        readonly List<PendingRequest> requests = new List<PendingRequest>();
        sealed class PendingRequest
        {
            public string Name;
            public string Id;
        }
        string OptionsPath { get { return Path.Combine(MessageFolder, "AutoResponse.config"); } }
        bool autoEnabled;
        string timestampFormat = "yyyyMMddHHmmssfff";
        bool autoTime = true;
        int idMode;
        readonly List<ResponseRule> rules = new List<ResponseRule>();
        sealed class ResponseRule
        {
            public bool Enabled;
            public string Request;
            public string File;
        }
        void LoadOptions()
        {
            if (!File.Exists(OptionsPath))
            {
                return;
            }
            var doc = XmlText.Parse(File.ReadAllText(OptionsPath));
            var root = doc.DocumentElement;
            autoEnabled = root.GetAttribute("enabled") == "true";
            autoTime = root.GetAttribute("autoTime") != "false";
            if (root.HasAttribute("format"))
            {
                timestampFormat = root.GetAttribute("format");
            }
            int.TryParse(root.GetAttribute("mode"), out idMode);
            if (idMode < 0 || idMode > 3)
            {
                idMode = 0;
            }
            rules.Clear();
            foreach (XmlElement item in root.SelectNodes("rule"))
            {
                rules.Add(new ResponseRule { Enabled = item.GetAttribute("enabled") == "true", Request = item.GetAttribute("request"), File = item.GetAttribute("file") });
            }
        }
        void SaveOptions()
        {
            Directory.CreateDirectory(MessageFolder);
            var doc = new XmlDocument();
            var root = doc.CreateElement("options");
            doc.AppendChild(root);
            root.SetAttribute("enabled", autoEnabled ? "true" : "false");
            root.SetAttribute("autoTime", autoTime ? "true" : "false");
            root.SetAttribute("format", timestampFormat);
            root.SetAttribute("mode", idMode.ToString());
            foreach (var rule in rules)
            {
                var item = doc.CreateElement("rule");
                item.SetAttribute("enabled", rule.Enabled ? "true" : "false");
                item.SetAttribute("request", rule.Request);
                item.SetAttribute("file", rule.File);
                root.AppendChild(item);
            }
            doc.Save(OptionsPath);
        }
        // 자동 응답은 수신한 메시지 자체의 ID를 사용하며 편집창은 변경하지 않는다.
        async Task HandleRequest(Session session, string xml)
        {
            try
            {
                var doc = XmlText.Parse(xml);
                string name = XmlText.Header(doc, "messageName");
                string id = XmlText.Header(doc, "transactionId");
                var rule = rules.FirstOrDefault(r => string.Equals(r.Request, name, StringComparison.OrdinalIgnoreCase));
                if (!name.StartsWith("REQUEST_", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("REPORT_", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                if (name.StartsWith("REPORT_", StringComparison.OrdinalIgnoreCase) && rule == null)
                {
                    return;
                }
                if (string.IsNullOrWhiteSpace(id))
                {
                    Report("Missing transactionId");
                    return;
                }
                var request = new PendingRequest { Name = name, Id = id };
                requests.Add(request);
                if (requests.Count > 1000)
                {
                    requests.RemoveAt(0);
                    Report("Pending request limit reached");
                }
                if (!autoEnabled || rule == null || !rule.Enabled)
                {
                    return;
                }
                if (Path.GetFileName(rule.File) != rule.File || !rule.File.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Invalid response file");
                }
                string template = File.ReadAllText(Path.Combine(MessageFolder, rule.File), Encoding.UTF8);
                string response = XmlText.Prepare(template, id, timestampFormat);
                await Send(session, response, "AUTO SEND");
                requests.Remove(request);
            }
            catch (Exception ex)
            {
                Report("AUTO/RECV: " + ex.Message);
            }
        }
        async Task ManualSend()
        {
            var session = current;
            if (session == null)
            {
                throw new InvalidOperationException("No connection");
            }
            if (idMode == 3 && !autoTime)
            {
                await Send(session, tx.Text);
                return;
            }
            var doc = XmlText.Parse(tx.Text);
            string name = XmlText.Header(doc, "messageName");
            string id = null;
            PendingRequest selected = null;
            if (idMode == 1 || (idMode == 0 && (name.StartsWith("REQUEST_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("REPORT_", StringComparison.OrdinalIgnoreCase))))
            {
                id = Guid.NewGuid().ToString();
            }
            else if (idMode == 2 || (idMode == 0 && name.StartsWith("reply_", StringComparison.OrdinalIgnoreCase)))
            {
                string expected = name.StartsWith("reply_", StringComparison.OrdinalIgnoreCase) ? "request_" + name.Substring(6) : "";
                var matches = requests.Where(r => idMode == 2 || string.Equals(r.Name, expected, StringComparison.OrdinalIgnoreCase) || string.Equals(r.Name, "REPORT_" + name.Substring(6), StringComparison.OrdinalIgnoreCase) || rules.Any(rule => rule.Request == r.Name && selectedFile != null && rule.File == Path.GetFileName(selectedFile))).ToList();
                if (matches.Count == 0)
                {
                    throw new InvalidOperationException("No matching request. Select Manual or New GUID in Settings.");
                }
                if (matches.Count == 1)
                {
                    selected = matches[0];
                }
                else
                {
                    using (var dialog = new Form { Text = "Select received transaction", Width = 760, Height = 300, StartPosition = FormStartPosition.CenterParent })
                    {
                        var list = new ListBox { Dock = DockStyle.Fill };
                        foreach (var item in matches)
                        {
                            list.Items.Add(item.Name + " | " + item.Id);
                        }
                        var ok = new Button { Text = "Select", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
                        dialog.Controls.Add(list); dialog.Controls.Add(ok);
                        if (dialog.ShowDialog(this) != DialogResult.OK || list.SelectedIndex < 0)
                        {
                            return;
                        }
                        selected = matches[list.SelectedIndex];
                    }
                }
                id = selected.Id;
            }
            else if (idMode == 0)
            {
                throw new InvalidOperationException("Unknown request/reply naming. Choose explicit ID mode in Settings.");
            }
            if (current != session)
            {
                throw new InvalidOperationException("Connection changed");
            }
            await Send(session, XmlText.Prepare(tx.Text, id, autoTime ? timestampFormat : null));
            if (selected != null)
            {
                requests.Remove(selected);
            }
        }
        // 설정 창: 메시지별 매핑과 수동 송신 옵션을 함께 관리한다.
        bool settingsOpen;
        void SettingsClick(object sender, EventArgs e)
        {
            if (settingsOpen || IsDisposed || Disposing)
            {
                return;
            }
            settingsOpen = true;
            try
            {
                ShowSettings();
            }
            catch (Exception ex)
            {
                LogSettingsError(ex);
                MessageBox.Show(this, ex.Message, "Settings error");
            }
            finally
            {
                settingsOpen = false;
            }
        }

        void LogSettingsError(Exception ex)
        {
            Report(ex.ToString());
            try
            {
                File.AppendAllText(Path.Combine(Application.StartupPath, "SettingsErrors.log"), DateTime.Now.ToString("O") + Environment.NewLine + ex + Environment.NewLine);
            }
            catch (Exception logError)
            {
                Report(logError.ToString());
            }
        }

        void ShowSettings()
        {
            Directory.CreateDirectory(MessageFolder);
            using (var dialog = new Form { Text = "Settings", Width = 850, Height = 500, StartPosition = FormStartPosition.CenterParent })
            {
                var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 85, WrapContents = true };
                var enabled = new CheckBox { Text = "Enable Auto Response", AutoSize = true, Checked = autoEnabled };
                var mode = new ComboBox { Width = 240, DropDownStyle = ComboBoxStyle.DropDownList };
                mode.Items.AddRange(new object[] { "Auto Request/Report/Reply", "New GUID", "Copy Received", "Manual" });
                mode.SelectedIndex = idMode;
                var time = new CheckBox { Text = "Auto TimeStamp", AutoSize = true, Checked = autoTime };
                var format = new TextBox { Width = 200, Text = timestampFormat };
                top.Controls.AddRange(new Control[] { enabled, mode, time, format });
                var grid = new DataGridView { Dock = DockStyle.Fill, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AllowUserToAddRows = true, AllowUserToDeleteRows = true };
                grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Enabled" });
                grid.Columns.Add("Request", "Received messageName");
                var fileColumn = new DataGridViewComboBoxColumn { HeaderText = "Response XML filename" };
                var files = Directory.GetFiles(MessageFolder, "*.xml");
                Array.Sort(files, CompareFileNames);
                foreach (var file in files)
                {
                    fileColumn.Items.Add(Path.GetFileName(file));
                }
                foreach (var rule in rules)
                {
                    if (!string.IsNullOrEmpty(rule.File) && !fileColumn.Items.Contains(rule.File))
                    {
                        fileColumn.Items.Add(rule.File);
                    }
                }
                grid.Columns.Add(fileColumn);
                foreach (var rule in rules)
                {
                    grid.Rows.Add(rule.Enabled, rule.Request, rule.File);
                }
                var save = new Button { Text = "Save", Dock = DockStyle.Bottom, Height = 35 };
                grid.DataError += (o, a) =>
                {
                    if (a.Exception != null)
                    {
                        LogSettingsError(a.Exception);
                    }
                    a.ThrowException = false;
                };
                save.Click += (o, a) =>
                {
                    try
                    {
                        grid.EndEdit();
                        DateTime.Now.ToString(format.Text, CultureInfo.InvariantCulture);
                        var updated = new List<ResponseRule>();
                        foreach (DataGridViewRow row in grid.Rows)
                        {
                            if (row.IsNewRow)
                            {
                                continue;
                            }
                            string request = Convert.ToString(row.Cells[1].Value).Trim();
                            string file = Convert.ToString(row.Cells[2].Value).Trim();
                            if (request.Length == 0 && file.Length == 0)
                            {
                                continue;
                            }
                            if (request.Length == 0)
                            {
                                throw new InvalidOperationException("Missing received messageName");
                            }
                            if (updated.Any(r => string.Equals(r.Request, request, StringComparison.OrdinalIgnoreCase)))
                            {
                                throw new InvalidOperationException("Duplicate messageName: " + request);
                            }
                            if (file.Length == 0 && request.StartsWith("REPORT_", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                            if (file.Length == 0 || Path.GetFileName(file) != file || !File.Exists(Path.Combine(MessageFolder, file)))
                            {
                                throw new InvalidOperationException("Missing response XML: " + request);
                            }
                            updated.Add(new ResponseRule { Enabled = row.Cells[0].Value is bool && (bool)row.Cells[0].Value, Request = request, File = file });
                        }
                        rules.Clear(); rules.AddRange(updated);
                        autoEnabled = enabled.Checked; autoTime = time.Checked; timestampFormat = format.Text; idMode = mode.SelectedIndex;
                        SaveOptions(); dialog.Close();
                    }
                    catch (Exception ex)
                    {
                        LogSettingsError(ex);
                        MessageBox.Show(dialog, ex.Message);
                    }
                };
                dialog.Controls.Add(grid);
                dialog.Controls.Add(top);
                dialog.Controls.Add(save);
                dialog.ShowDialog(this);
            }
        }
        void Stop()
        {
            ++generation;
            running = false;
            var s = current;
            current = null;
            if (s != null)
            {
                s.Dispose();
            }
            if (pending != null)
            {
                pending.Close();
            }
            pending = null;
            if (listener != null)
            {
                listener.Stop();
            }
            listener = null;
            status.Text = "Stopped";
            ip.Enabled = port.Enabled = encoding.Enabled = true;
            Report("Stopped");
        }
    }
}
