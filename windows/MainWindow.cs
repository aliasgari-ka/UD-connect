using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows;

namespace UnlimitedDevConnect
{
    internal sealed partial class MainWindow
    {
        private bool storeUnreadable;
        private System.Diagnostics.Process recoveryMonitor;

        internal void ConfigureClockPreference(Func<bool> load, Action<bool> save)
        {
            try { autoClock.IsChecked = load(); }
            catch { Notify("انتخاب قبلی همگام‌سازی ساعت خوانده نشد."); }
            autoClock.Click += (sender, args) =>
            {
                try { save(autoClock.IsChecked == true); }
                catch { report.Text = "انتخاب ساعت فقط برای این بار اعمال شد. ذخیرهٔ تنظیمات ممکن نشد."; }
            };
        }

        private async Task ImportLinks()
        {
            if (busy || connected) return;
            if (string.IsNullOrWhiteSpace(links.Text)) { ImportMessage("ابتدا لینک سرور یا اشتراک را وارد کنید."); return; }
            if (editing != null)
            {
                try
                {
                    var replacement = ProfileImporter.Parse(links.Text);
                    if (replacement.Profiles.Count != 1 || replacement.Rejected != 0)
                    {
                        ImportMessage("فقط یک لینک سرور معتبر وارد کنید.");
                        return;
                    }
                    CommitDirect(replacement.Profiles[0]);
                }
                catch (FormatException) { ImportMessage("اطلاعات سرور یا لینک تکراری را بررسی کنید."); }
                catch (Exception) { ImportMessage("ویرایش سرور انجام نشد."); }
                return;
            }
            await ImportEntries(links.Text.Trim(), false);
        }

        private async Task ImportEntries(string entry, bool fromDashboard)
        {
            Action<string> message = fromDashboard ? (Action<string>)Notify : ImportMessage;
            busy = true;
            UpdateControls();
            message("در حال خواندن ورودی…");
            try
            {
                string source = ProfileImporter.SubscriptionSource(entry);
                bool subscription = source != null;
                if (subscription) entry = source;
                if (subscription && !groups.ContainsKey(entry) && groups.Keys.Count(key => key.Length > 0) >= 20)
                {
                    message("ظرفیت ذخیرهٔ اشتراک‌ها تکمیل شده است.");
                    return;
                }
                int before = rows.Count;
                ImportResult result = await Task.Run(() => ProfileImporter.ImportAsync(entry));
                if (result.Profiles.Count > 0)
                {
                    if (subscription) groups[entry] = result.Profiles;
                    else
                    {
                        List<Profile> direct;
                        if (!groups.TryGetValue("", out direct)) direct = new List<Profile>();
                        var combined = direct.Concat(result.Profiles).GroupBy(p => p.SourceLink).Select(g => g.First()).ToList();
                        if (combined.Count > 2000)
                        {
                            message("حداکثر ۲۰۰۰ سرور دستی می‌توانید ذخیره کنید. تعداد کمتری وارد کنید.");
                            return;
                        }
                        groups[""] = combined;
                    }
                    DisplayProfiles();
                }
                int added = rows.Count - before;
                feedback.Text = subscription && result.Profiles.Count > 0
                    ? string.Format("اشتراک با {0} سرور خوانده شد.", result.Profiles.Count)
                    : added == 0 ? "سرور تازه‌ای اضافه نشد." : string.Format("{0} سرور اضافه شد.", added);
                if (result.Rejected > 0) feedback.Text += string.Format(" {0} ورودی نامعتبر یا ناسازگار بود.", result.Rejected);
                if (result.Profiles.Count == 0) { message(feedback.Text); return; }
                if (!connected)
                {
                    search.Clear();
                    SetCategory(subscription ? "SubscriptionRows" : "DirectRows", result.Profiles.First());
                }
                Notify(feedback.Text);
                SaveProfiles();
                if (!fromDashboard) HidePanel(true);
            }
            catch { message("ورودی خوانده نشد. نشانی اشتراک، ساعت و اینترنت را بررسی کنید."); }
            finally { FinishOperation(); }
        }

        private async Task RefreshSubscriptions()
        {
            if (busy || connected) return;
            string[] sources = groups.Keys.Where(key => key.Length > 0).ToArray();
            if (sources.Length == 0) return;
            busy = true;
            Notify("در حال تازه‌سازی اشتراک‌ها…");
            UpdateControls();
            try
            {
                int updated = 0;
                int rejected = 0;
                for (int offset = 0; offset < sources.Length && !closeRequested; offset += 4)
                {
                    var batch = sources.Skip(offset).Take(4).Select(async source =>
                    {
                        try { return new { Source = source, Result = await ProfileImporter.ImportAsync(source) }; }
                        catch { return new { Source = source, Result = (ImportResult)null }; }
                    });
                    foreach (var item in await Task.WhenAll(batch))
                    {
                        if (item.Result == null) continue;
                        rejected += item.Result.Rejected;
                        if (item.Result.Profiles.Count == 0) continue;
                        groups[item.Source] = item.Result.Profiles;
                        updated++;
                    }
                }
                feedback.Text = string.Format("{0} از {1} اشتراک تازه شد. {2} ورودی رد شد.", updated, sources.Length, rejected);
                if (updated > 0) { DisplayProfiles(); SaveProfiles(); }
            }
            finally { FinishOperation(); }
        }

        private void RemoveProfile()
        {
            Profile selected = Selected;
            if (busy || connected || selected == null) return;
            int previousIndex = servers.SelectedIndex;
            var row = (ServerRow)servers.SelectedItem;
            if (row.Manual) groups[""].Remove(selected);
            else
            {
                foreach (var group in groups.Where(pair => pair.Key.Length > 0))
                    group.Value.RemoveAll(item => item.SourceLink == selected.SourceLink);
            }
            if (groups.ContainsKey("") && groups[""].Count == 0) groups.Remove("");
            DisplayProfiles();
            if (servers.Items.Count > 0) servers.SelectedIndex = Math.Min(previousIndex, servers.Items.Count - 1);
            Notify(row.Manual ? "سرور دستی حذف شد." : "سرور از فهرست اشتراک‌ها حذف شد. ممکن است با تازه‌سازی برگردد.");
            SaveProfiles();
            UpdateControls();
        }

        private void SaveProfiles()
        {
            if (storeUnreadable)
            {
                Notify("فهرست قبلی خوانده نشد. تغییرات این نشست موقت است.");
                return;
            }
            try { ProfileStore.Save(groups); }
            catch { Notify("تغییرات فهرست فقط برای این نشست اعمال شد. ذخیرهٔ محلی انجام نشد."); }
        }

        private async Task ToggleConnection()
        {
            if (connecting)
            {
                cancelConnection = true;
                health.Text = connected ? "در حال لغو تعویض سرور…" : "پس از پایان مرحلهٔ جاری، اتصال لغو می‌شود.";
                UpdateControls();
                return;
            }
            if (busy) return;
            if (connected) { Disconnect(); return; }
            if (routing == null) { ShowSettings(); return; }
            if (updates.Required)
            {
                Find<System.Windows.Controls.Button>("GetUpdate").Focus();
                return;
            }
            Profile selected = Selected;
            if (selected == null) { ShowPanel("ImportPanel", "افزودن سرور یا اشتراک"); return; }
            connecting = true;
            busy = true;
            cancelConnection = false;
            SetState("در حال اتصال", selected.Name, muted);
            UpdateControls();
            try
            {
                if (proxyNeedsRecovery)
                {
                    WindowsIntegration.RecoverProxy();
                    proxyNeedsRecovery = false;
                }
                string clockReport = autoClock.IsChecked == true ? await WindowsIntegration.SynchronizeClockAsync() : "";
                report.Text = clockReport;
                if (cancelConnection) return;
                string dnsReport = await WindowsIntegration.DiagnoseDnsAsync(selected.Host, true);
                report.Text = clockReport.Length == 0 ? dnsReport : clockReport + Environment.NewLine + dnsReport;
                if (cancelConnection) return;
                health.Text = "هسته در حال راه‌اندازی است.";
                await engine.StartAsync(selected, routing);
                if (cancelConnection) return;
                health.Text = "مسیر پراکسی در حال آزمون است.";
                if (!await engine.ProbeAsync())
                {
                    SetState("خطا در اتصال", "آزمون پراکسی پاسخ نگرفت. ساعت، دی‌ان‌اس یا مسیر سرور را بررسی کنید.", danger);
                    return;
                }
                if (cancelConnection) return;
                if (!engine.IsRunning) throw new InvalidOperationException();
                EnsureRecoveryMonitor();
                proxyNeedsRecovery = true;
                WindowsIntegration.EnableProxy(engine.Port);
                connectedRow = CurrentRow;
                connected = true;
                SetState("متصل", "مسیر پراکسی تأیید شد. پراکسی ویندوز فعال است.", green);
            }
            catch
            {
                SetState("خطا در اتصال", "راه‌اندازی هسته یا پراکسی ویندوز انجام نشد. بستهٔ نصب و مسیر سرور را بررسی کنید.", danger);
            }
            finally
            {
                if (!connected)
                {
                    RestoreProxy();
                    engine.Stop();
                    if (cancelConnection) SetState("قطع", "اتصال لغو شد.", muted);
                }
                connecting = false;
                FinishOperation();
            }
        }

        private async Task SwitchServerAsync(ServerRow target, Func<ProxyEngine, Task<bool>> probe)
        {
            if (busy || !connected || target == null || target.Profile.SourceLink == Selected.SourceLink) return;
            if (updates.Required) { Find<System.Windows.Controls.Button>("GetUpdate").Focus(); return; }
            if (routing == null) { ShowSettings(); return; }
            connecting = busy = true;
            cancelConnection = false;
            SetState("تعویض سرور", "در حال بررسی " + target.Name, muted);
            ResetSpeedTest();
            UpdateControls();
            bool changed = false;
            try
            {
                changed = await engine.SwitchAsync(target.Profile, routing,
                    candidate => cancelConnection ? Task.FromResult(false) : probe(candidate),
                    () => connected && !cancelConnection && !updates.Required && !closeRequested);
            }
            catch (Exception) { changed = false; }
            finally
            {
                if (connected && changed)
                {
                    connectedRow = target;
                    duration.Restart();
                    Filter(target.Profile);
                    report.Text = "مسیر سرور جدید تأیید شد.";
                    SetState("متصل", "اتصال به " + target.Name + " برقرار شد.", green);
                }
                else if (connected)
                {
                    SetState("متصل", cancelConnection ? "تعویض لغو شد. سرور قبلی فعال است." :
                        "سرور جدید پاسخ نداد. سرور قبلی فعال است.", green);
                }
                connecting = false;
                FinishOperation();
            }
        }

        private void EnsureRecoveryMonitor()
        {
            if (recoveryMonitor != null && !recoveryMonitor.HasExited) return;
            if (recoveryMonitor != null) recoveryMonitor.Dispose();
            using (var current = System.Diagnostics.Process.GetCurrentProcess())
            {
                var start = new System.Diagnostics.ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath, "--watch-proxy " + current.Id)
                {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory
                };
                recoveryMonitor = System.Diagnostics.Process.Start(start);
                if (recoveryMonitor == null) throw new InvalidOperationException();
            }
        }

        private void Disconnect()
        {
            ResetSpeedTest();
            RestoreProxy();
            engine.Stop();
            bool wasConnected = connected;
            var selected = Selected;
            connected = false;
            connectedRow = null;
            if (wasConnected) Filter(selected);
            SetState("قطع", proxyNeedsRecovery ? "بازیابی پراکسی نیاز به بررسی دارد." : "تنظیمات پراکسی برنامه برداشته شد.", muted);
            UpdateControls();
        }

        private void RestoreProxy()
        {
            if (!proxyNeedsRecovery) return;
            try { WindowsIntegration.RestoreProxy(); proxyNeedsRecovery = false; }
            catch { report.Text = "بازیابی پراکسی ویندوز انجام نشد. برنامه در راه‌اندازی بعدی دوباره تلاش می‌کند."; }
        }

        private async Task Diagnose(Func<Task<string>> run)
        {
            if (busy) return;
            busy = true;
            report.Text = "در حال بررسی…";
            UpdateControls();
            try { report.Text = await run(); }
            catch { report.Text = "بررسی کامل نشد. دوباره تلاش کنید."; }
            finally { FinishOperation(); }
        }

        internal static async Task<string> TestServerRoute(Profile target)
        {
            if (NetworkTests.UsesUdp(target))
                return "برای این سرور از «آزمون پراکسی» پس از اتصال استفاده کنید.";
            try
            {
                await NetworkTests.ConnectAsync(target, 4500, System.Threading.CancellationToken.None).ConfigureAwait(false);
                return "اتصال مستقیم به درگاه سرور برقرار شد. آزمون پراکسی جداگانه انجام می‌شود.";
            }
            catch (TimeoutException)
            {
                return "پاسخی از درگاه سرور دریافت نشد. مسیر شبکه، فایروال و درگاه را بررسی کنید.";
            }
            catch (SocketException error)
            {
                if (error.SocketErrorCode == SocketError.AccessDenied)
                    return "ویندوز اجازهٔ اتصال را رد کرد. سیاست فایروال را با مدیر دستگاه بررسی کنید.";
                return "درگاه سرور در آزمون مستقیم در دسترس نبود. نشانی و مسیر شبکه را بررسی کنید.";
            }
        }

        private void HandleClosing(object sender, CancelEventArgs args)
        {
            if (pingTest != null) pingTest.Cancel();
            ResetSpeedTest();
            if (busy || download != null)
            {
                closeRequested = true;
                if (download != null) download.Cancel();
                cancelConnection = true;
                args.Cancel = true;
                return;
            }
            watchdog.Stop();
            StopUpdateChecks();
            Disconnect();
            engine.Dispose();
            if (recoveryMonitor != null) recoveryMonitor.Dispose();
            duration.Stop();
        }

        private void FinishOperation()
        {
            busy = false;
            UpdateControls();
            if (closeRequested) Close();
        }

    }
}
