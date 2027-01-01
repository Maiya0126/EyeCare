using EyeCare.Models;
using EyeCare.Services;

var failures = 0;
var passed = 0;

void Check(bool condition, string name)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"  PASS  {name}");
    }
    else
    {
        failures++;
        Console.WriteLine($"  FAIL  {name}");
    }
}

// 以本地时间构造测试时刻，再转 UTC 交给引擎（引擎内部会转回本地判断免打扰）。
DateTime Local(int hour, int minute, int second = 0) =>
    new DateTime(2027, 1, 1, hour, minute, second, DateTimeKind.Local);
DateTime Utc(int hour, int minute, int second = 0) => Local(hour, minute, second).ToUniversalTime();

ReminderEngine NewEngine(out AppSettings settings, bool quiet = false)
{
    settings = new AppSettings { QuietHoursEnabled = quiet, QuietStart = "22:00", QuietEnd = "08:00" };
    var engine = new ReminderEngine(settings);
    engine.Start(Utc(9, 0));
    return engine;
}

Console.WriteLine("== 20-20-20 周期与持续时长 ==");
{
    var engine = NewEngine(out _, quiet: false);
    var eye = engine.Find(ReminderIds.EyeCare)!;
    int raised = 0, ended = 0;
    engine.ReminderRaised += _ => raised++;
    engine.ReminderEnded += (_, _) => ended++;

    var due = Utc(9, 20);
    engine.Tick(due.AddSeconds(-1));
    Check(raised == 0 && eye.State == ReminderState.Running, "20 分钟前不触发");
    Check(Math.Abs((engine.GetRemaining(eye, Utc(9, 0)) - TimeSpan.FromMinutes(20)).TotalSeconds) < 0.01, "启动时剩余 20:00");

    engine.Tick(due);
    Check(raised == 1 && eye.IsActive && eye.State == ReminderState.Active, "到点触发并进入提醒中");

    engine.Tick(due.AddSeconds(19));
    Check(eye.IsActive, "19 秒时仍在提醒中");
    engine.Tick(due.AddSeconds(20));
    Check(ended == 1 && !eye.IsActive && eye.State == ReminderState.Running, "20 秒后提醒结束");
    Check(Math.Abs((engine.GetRemaining(eye, due.AddSeconds(20)) - TimeSpan.FromMinutes(19).Add(TimeSpan.FromSeconds(40))).TotalSeconds) < 0.01, "下一次在触发后 20 分钟");
}

Console.WriteLine("== 睡眠后不补发 ==");
{
    var engine = NewEngine(out _, quiet: false);
    var eye = engine.Find(ReminderIds.EyeCare)!;
    int raised = 0;
    engine.ReminderRaised += r => { if (r.Id == ReminderIds.EyeCare) raised++; };

    var wake = Utc(9, 0).AddHours(3);
    engine.Tick(wake);
    Check(raised == 1, "跨越多个周期后只触发一次");
    engine.Tick(wake.AddSeconds(1));
    Check(raised == 1, "下一 tick 不重复触发");
    Check(Math.Abs((eye.NextDueUtc - (wake + TimeSpan.FromMinutes(20))).TotalSeconds) < 0.01, "按唤醒时刻重新排下一周期");
}

Console.WriteLine("== 单项暂停与恢复 ==");
{
    var engine = NewEngine(out _, quiet: false);
    var eye = engine.Find(ReminderIds.EyeCare)!;
    int raised = 0;
    engine.ReminderRaised += r => { if (r.Id == ReminderIds.EyeCare) raised++; };

    engine.Tick(Utc(9, 0));
    engine.Tick(Utc(9, 5));
    engine.PauseItem(eye, Utc(9, 5));
    Check(eye.State == ReminderState.Paused && eye.IsPaused, "暂停后状态为 Paused");
    Check(Math.Abs((engine.GetRemaining(eye, Utc(9, 5)) - TimeSpan.FromMinutes(15)).TotalSeconds) < 0.01, "暂停时剩余 15:00");

    engine.Tick(Utc(9, 30));
    Check(raised == 0 && engine.GetRemaining(eye, Utc(9, 30)) == TimeSpan.FromMinutes(15), "暂停期间不触发且倒计时冻结");

    engine.ResumeItem(eye, Utc(9, 30));
    Check(eye.State == ReminderState.Running, "恢复后回到运行中");
    engine.Tick(Utc(9, 44).AddSeconds(59));
    Check(raised == 0, "恢复后剩余 15 分钟，不到点不触发");
    engine.Tick(Utc(9, 45));
    Check(raised == 1, "恢复后从冻结的剩余时间继续");
}

Console.WriteLine("== 全局暂停 ==");
{
    var engine = NewEngine(out _, quiet: false);
    var eye = engine.Find(ReminderIds.EyeCare)!;
    var water = engine.Find(ReminderIds.Water)!;
    var sit = engine.Find(ReminderIds.Sedentary)!;
    int raised = 0, waterRaised = 0;
    engine.ReminderRaised += r =>
    {
        if (r.Id == ReminderIds.EyeCare) raised++;
        if (r.Id == ReminderIds.Water) waterRaised++;
    };

    engine.PauseItem(water, Utc(9, 0));          // 喝水先单项暂停
    engine.Tick(Utc(9, 10));
    engine.PauseAll(Utc(9, 10));                  // 全局暂停
    Check(engine.GlobalPaused, "全局暂停标志");
    Check(engine.GetState(eye) == ReminderState.GlobalPaused && engine.GetState(sit) == ReminderState.GlobalPaused, "运行项进入全局暂停");
    Check(engine.GetState(water) == ReminderState.GlobalPaused && water.IsPaused, "单项暂停项保留单项暂停标记");

    var eyeFrozen = engine.GetRemaining(eye, Utc(9, 10));
    var sitFrozen = engine.GetRemaining(sit, Utc(9, 10));
    engine.Tick(Utc(10, 30));
    Check(raised == 0, "全局暂停期间长时间不触发");
    Check(engine.GetRemaining(eye, Utc(10, 30)) == eyeFrozen && engine.GetRemaining(sit, Utc(10, 30)) == sitFrozen, "全局暂停期间倒计时冻结");

    engine.ResumeAll(Utc(10, 30));
    Check(!engine.GlobalPaused && engine.GetState(eye) == ReminderState.Running && engine.GetState(sit) == ReminderState.Running, "全局恢复后运行项继续");
    Check(engine.GetState(water) == ReminderState.Paused && water.IsPaused, "全局恢复后单项暂停保持不变");
    Check(engine.GetRemaining(eye, Utc(10, 30)) == eyeFrozen, "运行项从冻结剩余继续");

    engine.Tick(Utc(10, 30) + eyeFrozen - TimeSpan.FromSeconds(1));
    Check(raised == 0, "恢复后差 1 秒不触发");
    engine.Tick(Utc(10, 30) + eyeFrozen);
    Check(raised == 1, "恢复后按冻结剩余触发");

    engine.ResumeItem(water, Utc(10, 30));
    engine.Tick(Utc(11, 29).AddSeconds(59));
    Check(waterRaised == 0, "单项暂停恢复后剩余 60 分钟，差 1 秒不触发");
    engine.Tick(Utc(11, 30));
    Check(waterRaised == 1 && water.IsActive, "单项暂停恢复后按原剩余 60 分钟继续");
}

Console.WriteLine("== 免打扰时段 ==");
{
    Check(QuietHours.IsQuiet("22:00", "08:00", Local(23, 0)), "跨夜 23:00 在时段内");
    Check(QuietHours.IsQuiet("22:00", "08:00", Local(7, 59)), "跨夜 07:59 在时段内");
    Check(!QuietHours.IsQuiet("22:00", "08:00", Local(8, 0)), "跨夜 08:00 结束");
    Check(!QuietHours.IsQuiet("22:00", "08:00", Local(12, 0)), "跨夜 12:00 不在时段内");
    Check(QuietHours.IsQuiet("12:00", "14:00", Local(13, 0)), "日间时段 13:00 在时段内");
    Check(!QuietHours.IsQuiet("12:00", "14:00", Local(14, 0)), "日间时段右边界不包含");
    Check(!QuietHours.IsQuiet("12:00", "12:00", Local(12, 0)), "起止相同视为关闭");
    Check(!QuietHours.IsQuiet("bad", "08:00", Local(23, 0)), "非法格式不生效");

    var engine = NewEngine(out _, quiet: true);
    var eye = engine.Find(ReminderIds.EyeCare)!;
    int raised = 0;
    engine.ReminderRaised += _ => raised++;

    engine.Start(Utc(22, 0));
    engine.Tick(Utc(22, 20));
    Check(raised == 0 && !eye.IsActive && eye.SkippedInQuiet == 1, "免打扰时段内触发被静默跳过并计数");
    Check(Math.Abs((eye.NextDueUtc - Utc(22, 40)).TotalSeconds) < 0.01, "跳过后的下一次按新周期排定");
    engine.Tick(Utc(8, 0));
    Check(eye.SkippedInQuiet >= 1, "跨夜时段内持续跳过");
}

Console.WriteLine("== 免打扰开始时结束正在进行的提醒 ==");
{
    var settings = new AppSettings { QuietHoursEnabled = true, QuietStart = "12:00", QuietEnd = "14:00" };
    var engine = new ReminderEngine(settings);
    var eye = settings.Reminders.First(r => r.Id == ReminderIds.EyeCare);
    eye.IntervalMinutes = 19;
    eye.DurationSeconds = 120;
    engine.Start(Utc(11, 40));
    var rt = engine.Find(ReminderIds.EyeCare)!;
    int ended = 0;
    engine.ReminderEnded += (r, reason) => { if (r.Id == ReminderIds.EyeCare && reason == ReminderEndReason.QuietHours) ended++; };
    engine.Tick(Utc(11, 59));
    Check(rt.IsActive, "11:59 触发，持续 120 秒");
    engine.Tick(Utc(12, 0));
    Check(ended == 1 && !rt.IsActive, "进入免打扰时结束当前提醒");
    engine.Tick(Utc(12, 1));
    Check(!rt.IsActive && rt.SkippedInQuiet == 0, "之后免打扰期间不重新触发");
}

Console.WriteLine("== 完成 / 稍后 / 跳过 ==");
{
    var engine = NewEngine(out _, quiet: false);
    var eye = engine.Find(ReminderIds.EyeCare)!;
    engine.Tick(Utc(9, 20));
    Check(eye.IsActive, "9:20 触发");
    engine.Snooze(eye, Utc(9, 20));
    Check(!eye.IsActive && eye.NextDueUtc == Utc(9, 25), "稍后 5 分钟");
    engine.Tick(Utc(9, 25));
    Check(eye.IsActive, "9:25 再次触发");
    engine.Skip(eye, Utc(9, 25));
    Check(!eye.IsActive && eye.NextDueUtc == Utc(9, 45), "跳过后重新开始 20 分钟周期");
    engine.Tick(Utc(9, 45));
    Check(eye.IsActive, "9:45 触发");
    engine.Complete(eye, Utc(9, 46));
    Check(!eye.IsActive && eye.NextDueUtc == Utc(10, 5), "完成后下一次保持 9:45 加 20 分钟");
}

Console.WriteLine("== 开关与修改间隔 ==");
{
    var engine = NewEngine(out _, quiet: false);
    var eye = engine.Find(ReminderIds.EyeCare)!;
    engine.Tick(Utc(9, 10));
    engine.SetEnabled(eye, false, Utc(9, 10));
    Check(eye.State == ReminderState.Disabled, "关闭后 Disabled");
    engine.Tick(Utc(9, 30));
    Check(!eye.IsActive && eye.State == ReminderState.Disabled, "关闭状态不触发");
    engine.SetEnabled(eye, true, Utc(9, 30));
    Check(eye.State == ReminderState.Running && eye.NextDueUtc == Utc(9, 50), "重新开启从当前时刻排下一周期");

    eye.Config.IntervalMinutes = 5;
    engine.OnIntervalChanged(eye, Utc(9, 31));
    Check(eye.NextDueUtc == Utc(9, 36), "修改间隔后重置当前周期");

    var eng2 = NewEngine(out _, quiet: false);
    var eye2 = eng2.Find(ReminderIds.EyeCare)!;
    eng2.PauseItem(eye2, Utc(9, 0));
    eye2.Config.IntervalMinutes = 10;
    eng2.OnIntervalChanged(eye2, Utc(9, 3));
    Check(eng2.GetRemaining(eye2, Utc(9, 3)) == TimeSpan.FromMinutes(10), "暂停中修改间隔更新冻结剩余");
}

Console.WriteLine("== 全局暂停期间开关项 ==");
{
    var engine = NewEngine(out _, quiet: false);
    var eye = engine.Find(ReminderIds.EyeCare)!;
    engine.PauseAll(Utc(9, 5));
    engine.SetEnabled(eye, false, Utc(9, 6));
    Check(engine.GetState(eye) == ReminderState.Disabled, "全局暂停期间关闭项直接 Disabled");
    engine.SetEnabled(eye, true, Utc(9, 7));
    Check(engine.GetState(eye) == ReminderState.GlobalPaused && engine.GetRemaining(eye, Utc(9, 9)) == TimeSpan.FromMinutes(20), "全局暂停期间重新开启项保持冻结的新周期");
    engine.ResumeAll(Utc(9, 10));
    Check(eye.NextDueUtc == Utc(9, 30), "全局恢复后新开启项按新周期运行");
}

Console.WriteLine("== 配置校验 ==");
{
    var s = new AppSettings { Opacity = 5, QuietStart = "25:00", QuietEnd = "bad" };
    s.Reminders.RemoveAll(r => r.Id == ReminderIds.Water);
    s.Reminders.Add(new ReminderConfig { Id = "unknown", Name = "x" });
    SettingsService.Normalize(s);
    Check(s.Opacity == 1, "不透明度夹取到 0 到 1");
    Check(s.QuietStart == "22:00" && s.QuietEnd == "08:00", "非法免打扰时间回退默认");
    Check(s.Reminders.Count == 3 && s.Reminders.Any(r => r.Id == ReminderIds.Water), "缺失提醒项补默认，未知项剔除");
    Check(s.Reminders[0].Id == ReminderIds.EyeCare && s.Reminders[1].Id == ReminderIds.Sedentary && s.Reminders[2].Id == ReminderIds.Water,
        "缺失提醒项补默认，并保留默认顺序");

    var defaults = new AppSettings();
    Check(defaults.EdgeHideEnabled, "贴边隐藏默认开启");
    var off = new AppSettings { EdgeHideEnabled = false };
    SettingsService.Normalize(off);
    Check(!off.EdgeHideEnabled, "配置校验保留贴边隐藏开关");
}

Console.WriteLine("== 自定义倒计时：添加、裁剪与删除 ==");
{
    var settings = new AppSettings();
    var engine = new CountdownEngine(settings);
    var tomato = engine.Add("  番茄钟  ", "  专注 25 分钟  ", 1500);
    var blank = engine.Add("", "x", 0);
    var longItem = engine.Add(new string('长', 50), new string('文', 220), 999999);

    Check(engine.Items.Count == 3, "可添加多个自定义倒计时");
    Check(tomato.Config.Title == "番茄钟" && tomato.Config.Content == "专注 25 分钟" && tomato.Config.DurationSeconds == 1500,
        "标题和内容去除首尾空白并保留");
    Check(blank.Config.Title == "自定义倒计时" && blank.Config.DurationSeconds == 1,
        "空标题回退默认，时长下限 1 秒");
    Check(longItem.Config.Title.Length == 40 && longItem.Config.Content.Length == 200 && longItem.Config.DurationSeconds == 86400,
        "标题、内容与时长按上限裁剪");
    Check(settings.CustomCountdowns.Count == 3 && ReferenceEquals(settings.CustomCountdowns[0], tomato.Config),
        "自定义倒计时写入配置模型");

    Check(engine.Remove(tomato.Id) && engine.Items.Count == 2 && settings.CustomCountdowns.Count == 2 && engine.Find(tomato.Id) is null,
        "删除后从引擎和配置模型移除");
    Check(!engine.Remove("missing"), "删除不存在的条目返回 false");
}

Console.WriteLine("== 自定义倒计时：开始、到点与重新开始 ==");
{
    var settings = new AppSettings();
    var engine = new CountdownEngine(settings);
    var runtime = engine.Add("煮面", "关火", 30);
    var finished = 0;
    engine.CountdownFinished += _ => finished++;

    Check(runtime.State == CountdownState.Idle, "新增后处于待开始");
    Check(engine.GetRemaining(runtime, Utc(9, 0)) == TimeSpan.FromSeconds(30) && engine.GetProgress(runtime, Utc(9, 0)) == 0,
        "待开始时显示完整时长，进度为 0");

    engine.Start(runtime, Utc(9, 0));
    Check(runtime.State == CountdownState.Running, "开始后进入进行中");
    engine.Tick(Utc(9, 0).AddSeconds(29));
    Check(finished == 0 && runtime.State == CountdownState.Running && engine.GetRemaining(runtime, Utc(9, 0).AddSeconds(29)) == TimeSpan.FromSeconds(1),
        "到点前 1 秒仍在运行");

    engine.Tick(Utc(9, 0).AddSeconds(30));
    Check(finished == 1 && runtime.State == CountdownState.Finished && engine.GetRemaining(runtime, Utc(9, 0).AddSeconds(30)) == TimeSpan.Zero,
        "到点结束并触发一次提示事件");
    Check(Math.Abs(engine.GetProgress(runtime, Utc(9, 0).AddSeconds(30)) - 1) < 0.001, "结束后进度为 1");
    engine.Tick(Utc(9, 0).AddSeconds(31));
    Check(finished == 1, "结束后不重复触发");

    engine.Start(runtime, Utc(9, 2));
    Check(runtime.State == CountdownState.Running && engine.GetRemaining(runtime, Utc(9, 2)) == TimeSpan.FromSeconds(30),
        "已结束的倒计时可重新开始并恢复完整时长");
}

Console.WriteLine("== 自定义倒计时：暂停、继续、重置与编辑 ==");
{
    var settings = new AppSettings();
    var engine = new CountdownEngine(settings);
    var runtime = engine.Add("测试", "", 10);
    var finished = 0;
    engine.CountdownFinished += _ => finished++;

    engine.Start(runtime, Utc(9, 0));
    engine.Tick(Utc(9, 0).AddSeconds(4));
    engine.Pause(runtime, Utc(9, 0).AddSeconds(4));
    Check(runtime.State == CountdownState.Paused && engine.GetRemaining(runtime, Utc(9, 0).AddSeconds(4)) == TimeSpan.FromSeconds(6),
        "暂停时冻结剩余时间");

    engine.Tick(Utc(9, 10));
    Check(finished == 0 && engine.GetRemaining(runtime, Utc(9, 10)) == TimeSpan.FromSeconds(6), "暂停期间不结束且剩余不变");

    engine.Start(runtime, Utc(9, 10));
    Check(runtime.State == CountdownState.Running, "继续后回到进行中");
    engine.Tick(Utc(9, 10).AddSeconds(5));
    Check(finished == 0, "继续后差 1 秒不触发");
    engine.Tick(Utc(9, 10).AddSeconds(6));
    Check(finished == 1 && runtime.State == CountdownState.Finished, "继续后从冻结剩余走到 0");

    engine.Reset(runtime);
    Check(runtime.State == CountdownState.Idle && engine.GetRemaining(runtime, Utc(9, 11)) == TimeSpan.FromSeconds(10),
        "重置回到待开始并恢复完整时长");

    engine.Start(runtime, Utc(9, 11));
    engine.Update(runtime, "新标题", "新内容", 20);
    Check(runtime.State == CountdownState.Idle && runtime.Config.Title == "新标题" && runtime.Config.Content == "新内容"
        && runtime.Config.DurationSeconds == 20 && engine.GetRemaining(runtime, Utc(9, 11)) == TimeSpan.FromSeconds(20),
        "编辑后更新文案与时长并回到待开始");
}

Console.WriteLine("== 自定义倒计时：全局暂停 ==");
{
    var settings = new AppSettings();
    var engine = new CountdownEngine(settings);
    var first = engine.Add("一", "", 10);
    var second = engine.Add("二", "", 20);
    var finished = new List<string>();
    engine.CountdownFinished += r => finished.Add(r.Id);

    engine.Start(first, Utc(9, 0));
    engine.Tick(Utc(9, 0).AddSeconds(3));
    engine.PauseAll(Utc(9, 0).AddSeconds(3));
    Check(engine.GlobalPaused && first.State == CountdownState.GlobalPaused && engine.GetRemaining(first, Utc(9, 10)) == TimeSpan.FromSeconds(7),
        "全局暂停冻结进行中的倒计时");

    engine.Tick(Utc(9, 10));
    Check(finished.Count == 0, "全局暂停期间不到点");
    engine.Start(second, Utc(9, 10));
    Check(second.State == CountdownState.GlobalPaused, "全局暂停期间开始的倒计时也进入暂停");

    engine.ResumeAll(Utc(9, 10));
    Check(!engine.GlobalPaused && first.State == CountdownState.Running && second.State == CountdownState.Running,
        "全局恢复后继续运行");
    engine.Tick(Utc(9, 10).AddSeconds(6).AddMilliseconds(999));
    Check(finished.Count == 0, "全局恢复后按冻结剩余继续，差 1 秒不触发");
    engine.Tick(Utc(9, 10).AddSeconds(7));
    Check(finished.Count == 1 && finished[0] == first.Id, "第一个按冻结剩余结束");
    engine.Tick(Utc(9, 10).AddSeconds(19));
    Check(finished.Count == 1, "第二个按完整时长继续，差 1 秒不触发");
    engine.Tick(Utc(9, 10).AddSeconds(20));
    Check(finished.Count == 2 && finished[1] == second.Id, "第二个按完整时长结束");
}

Console.WriteLine("== 自定义倒计时：免打扰时段静默结束 ==");
{
    var settings = new AppSettings { QuietHoursEnabled = true, QuietStart = "22:00", QuietEnd = "08:00" };
    var engine = new CountdownEngine(settings);
    var runtime = engine.Add("夜间", "", 60);
    var finished = 0;
    engine.CountdownFinished += _ => finished++;

    engine.Start(runtime, Utc(21, 59, 30));
    engine.Tick(Utc(22, 0, 30));
    Check(runtime.State == CountdownState.Finished && finished == 0, "免打扰时段内到点静默标记已结束");
    engine.Reset(runtime);
    engine.Start(runtime, Utc(22, 5));
    engine.Tick(Utc(22, 6));
    Check(runtime.State == CountdownState.Finished && finished == 0, "免打扰时段内启动的倒计时到点也不弹窗");
}

Console.WriteLine("== 自定义倒计时：配置校验 ==");
{
    var s = new AppSettings
    {
        CustomCountdowns = new List<CustomCountdownConfig>
        {
            null!,
            new() { Id = "", Title = "  ", Content = " 留空标题 ", DurationSeconds = 0 },
            new() { Id = "dup", Title = new string('A', 50), Content = new string('B', 220), DurationSeconds = 999999 },
            new() { Id = "dup", Title = "重复编号", Content = "保留", DurationSeconds = -5 },
        },
    };
    SettingsService.Normalize(s);
    Check(s.CustomCountdowns.Count == 3, "配置校验剔除空条目");
    Check(s.CustomCountdowns.All(c => !string.IsNullOrWhiteSpace(c.Id)) && s.CustomCountdowns.Select(c => c.Id).Distinct().Count() == 3,
        "空编号自动生成，重复编号重新分配");
    Check(s.CustomCountdowns[0].Title == "自定义倒计时" && s.CustomCountdowns[0].Content == "留空标题" && s.CustomCountdowns[0].DurationSeconds == 1,
        "空标题回退默认，时长夹取到下限");
    Check(s.CustomCountdowns[1].Title.Length == 40 && s.CustomCountdowns[1].Content.Length == 200 && s.CustomCountdowns[1].DurationSeconds == 86400,
        "超长文案与超长时长被裁剪");
    Check(s.CustomCountdowns[2].Title == "重复编号" && s.CustomCountdowns[2].DurationSeconds == 1, "其他条目保留并修正时长");
}

Console.WriteLine("== 拖动排序：提醒与倒计时顺序持久化 ==");
{
    var s = new AppSettings();
    var engine = new ReminderEngine(s);
    engine.Move(2, 0);
    Check(engine.Items[0].Id == ReminderIds.Water && engine.Items[1].Id == ReminderIds.EyeCare
        && engine.Items[2].Id == ReminderIds.Sedentary, "提醒项可调整顺序");
    Check(s.Reminders.Select(r => r.Id).SequenceEqual(new[] { ReminderIds.Water, ReminderIds.EyeCare, ReminderIds.Sedentary }),
        "提醒顺序同步回配置列表");

    SettingsService.Normalize(s);
    var reloaded = new ReminderEngine(s);
    Check(reloaded.Items.Select(r => r.Id).SequenceEqual(new[] { ReminderIds.Water, ReminderIds.EyeCare, ReminderIds.Sedentary }),
        "配置校验与重新加载后保留提醒顺序");

    reloaded.Move(0, 99);
    Check(reloaded.Items[2].Id == ReminderIds.Water && s.Reminders[2].Id == ReminderIds.Water, "越界目标位置夹取到末尾");
    reloaded.Move(-1, 0);
    reloaded.Move(0, 0);
    Check(reloaded.Items.Select(r => r.Id).SequenceEqual(new[] { ReminderIds.EyeCare, ReminderIds.Sedentary, ReminderIds.Water }),
        "非法或原位移动不改变顺序");

    var cs = new AppSettings();
    var countdowns = new CountdownEngine(cs);
    var a = countdowns.Add("A", "", 60);
    var b = countdowns.Add("B", "", 60);
    var c = countdowns.Add("C", "", 60);
    countdowns.Move(2, 0);
    Check(countdowns.Items.Select(x => x.Id).SequenceEqual(new[] { c.Id, a.Id, b.Id }), "倒计时可调整顺序");
    Check(cs.CustomCountdowns.Select(x => x.Id).SequenceEqual(new[] { c.Id, a.Id, b.Id }), "倒计时顺序同步回配置列表");

    SettingsService.Normalize(cs);
    var reloadedCountdowns = new CountdownEngine(cs);
    Check(reloadedCountdowns.Items.Select(x => x.Id).SequenceEqual(new[] { c.Id, a.Id, b.Id }),
        "配置校验与重新加载后保留倒计时顺序");
    Check(reloadedCountdowns.Find(c.Id)?.Config.Title == "C", "倒计时配置内容保持不变");
}

Console.WriteLine("== 自定义倒计时：到具体时间 ==");
{
    DateTime LocalAt(int year, int month, int day, int hour, int minute, int second = 0) =>
        new(year, month, day, hour, minute, second, DateTimeKind.Local);

    var settings = new AppSettings();
    var engine = new CountdownEngine(settings);
    var now = LocalAt(2027, 1, 1, 22, 0).ToUniversalTime();
    var targetLocal = LocalAt(2027, 1, 1, 23, 30);
    var targetText = CustomCountdownConfig.FormatTargetTime(targetLocal);
    Check(targetText == "2027-01-01 23:30:00", "目标时间格式化为统一字符串");
    Check(CustomCountdownConfig.TryParseTargetTime("2027-01-01 23:30", out var parsedMinute)
        && parsedMinute == targetLocal, "目标时间解析支持分钟格式");
    Check(CustomCountdownConfig.TryParseTargetTime(targetText, out var parsed)
        && parsed.Kind == DateTimeKind.Local && parsed == targetLocal, "目标时间解析为本地时间");
    Check(!CustomCountdownConfig.TryParseTargetTime("not-a-time", out _), "非法目标时间解析失败");

    var runtime = engine.Add("跨天倒计时", "说明", CountdownMode.TargetTime, 300, targetText);
    Check(runtime.Config.Mode == CountdownMode.TargetTime && runtime.Config.TargetTime == targetText,
        "新建保存目标时间模式与时间");
    Check(runtime.State == CountdownState.Idle && engine.GetRemaining(runtime, now) == TimeSpan.FromMinutes(90),
        "待开始时按目标时间显示剩余");
    Check(engine.GetRemaining(runtime, now.AddMinutes(30)) == TimeSpan.FromMinutes(60),
        "待开始剩余随当前时间动态变化");

    engine.Start(runtime, now);
    Check(runtime.State == CountdownState.Running && runtime.EndUtc == targetLocal.ToUniversalTime(),
        "开始后结束时刻为目标时间");
    Check(runtime.Total == TimeSpan.FromMinutes(90) && engine.GetRemaining(runtime, now) == TimeSpan.FromMinutes(90),
        "目标倒计时记录初始总时长");
    engine.Pause(runtime, now.AddMinutes(20));
    Check(engine.GetRemaining(runtime, now.AddMinutes(50)) == TimeSpan.FromMinutes(70), "目标倒计时暂停冻结剩余");
    engine.Start(runtime, now.AddMinutes(50));
    Check(runtime.State == CountdownState.Running
        && engine.GetRemaining(runtime, now.AddMinutes(50)) == TimeSpan.FromMinutes(70), "目标倒计时继续按剩余运行");
    var finished = 0;
    engine.CountdownFinished += _ => finished++;
    engine.Tick(targetLocal.ToUniversalTime());
    Check(runtime.State == CountdownState.Running, "暂停继续后结束时刻按剩余时长顺延");
    engine.Tick(now.AddMinutes(120).AddSeconds(-1));
    Check(runtime.State == CountdownState.Running, "顺延结束前1秒仍在运行");
    engine.Tick(now.AddMinutes(120));
    Check(runtime.State == CountdownState.Finished && finished == 1, "顺延结束时刻到点并触发一次提示");
    engine.Start(runtime, targetLocal.ToUniversalTime().AddMinutes(5));
    Check(runtime.State == CountdownState.Finished, "按时间倒计时结束后不能重新开始");

    var exact = engine.Add("准点结束", "", CountdownMode.TargetTime, 60, targetText);
    engine.Start(exact, now);
    var beforeExact = finished;
    engine.Tick(targetLocal.ToUniversalTime().AddSeconds(-1));
    Check(exact.State == CountdownState.Running, "目标时间前1秒仍在运行");
    engine.Tick(targetLocal.ToUniversalTime());
    Check(exact.State == CountdownState.Finished && exact.Remaining == TimeSpan.Zero && finished == beforeExact + 1,
        "到目标时间整点结束并触发一次提示");

    var longTarget = LocalAt(2027, 1, 5, 9, 0);
    var longRuntime = engine.Add("多天后", "", CountdownMode.TargetTime, 60,
        CustomCountdownConfig.FormatTargetTime(longTarget));
    engine.Start(longRuntime, now);
    Check(longRuntime.State == CountdownState.Running
        && engine.GetRemaining(longRuntime, now) == longTarget.ToUniversalTime() - now, "目标时间允许超过24小时");

    var expired = engine.Add("已过期", "", CountdownMode.TargetTime, 60,
        CustomCountdownConfig.FormatTargetTime(LocalAt(2027, 1, 1, 21, 0)));
    Check(engine.IsExpired(expired, now) && engine.GetRemaining(expired, now) == TimeSpan.Zero,
        "过期目标显示为已过期且剩余为0");
    engine.Start(expired, now);
    Check(expired.State == CountdownState.Idle, "过期目标不能开始");

    var updated = engine.Add("原时长", "", 60);
    engine.Start(updated, now);
    var futureText = CustomCountdownConfig.FormatTargetTime(LocalAt(2027, 1, 2, 8, 0));
    engine.Update(updated, "改成目标", "内容", CountdownMode.TargetTime, 60, futureText, now);
    Check(updated.Config.Mode == CountdownMode.TargetTime && updated.Config.TargetTime == futureText
        && updated.State == CountdownState.Idle, "编辑切换到目标时间后回到待开始");
    Check(engine.GetRemaining(updated, now) == LocalAt(2027, 1, 2, 8, 0).ToUniversalTime() - now,
        "编辑后按新目标计算剩余");
    engine.Update(updated, "改回时长", "", CountdownMode.Duration, 90, futureText, now);
    Check(updated.Config.Mode == CountdownMode.Duration && updated.Config.TargetTime == ""
        && engine.GetRemaining(updated, now) == TimeSpan.FromSeconds(90), "编辑切换回时长清空目标时间");

    var resetRuntime = engine.Add("重置目标", "", CountdownMode.TargetTime, 300, targetText);
    engine.Start(resetRuntime, now.AddMinutes(10));
    engine.Reset(resetRuntime, now.AddMinutes(10));
    Check(resetRuntime.State == CountdownState.Idle
        && engine.GetRemaining(resetRuntime, now.AddMinutes(10)) == targetLocal.ToUniversalTime() - now.AddMinutes(10),
        "重置后按当前时间重新计算目标剩余");

    var globalRuntime = engine.Add("全局暂停", "", CountdownMode.TargetTime, 300, targetText);
    engine.Start(globalRuntime, now);
    engine.PauseAll(now.AddMinutes(5));
    Check(engine.GetRemaining(globalRuntime, now.AddMinutes(40)) == TimeSpan.FromMinutes(85),
        "全局暂停冻结目标倒计时剩余");
    engine.ResumeAll(now.AddMinutes(40));
    Check(globalRuntime.State == CountdownState.Running
        && engine.GetRemaining(globalRuntime, now.AddMinutes(40)) == TimeSpan.FromMinutes(85),
        "全局恢复后目标倒计时按冻结剩余继续");

    Check(new CustomCountdownConfig().Mode == CountdownMode.Duration, "旧配置缺少模式时默认按时长");
    var normalized = new AppSettings
    {
        CustomCountdowns = new List<CustomCountdownConfig>
        {
            new() { Id = "t1", Title = "目标", Mode = CountdownMode.TargetTime, TargetTime = "2027-01-02 8:05", DurationSeconds = 999999 },
            new() { Id = "t2", Title = "非法", Mode = CountdownMode.TargetTime, TargetTime = "bad", DurationSeconds = 60 },
            new() { Id = "t3", Title = "时长", Mode = CountdownMode.Duration, TargetTime = targetText, DurationSeconds = 0 },
        },
    };
    SettingsService.Normalize(normalized);
    Check(normalized.CustomCountdowns[0].Mode == CountdownMode.TargetTime
        && normalized.CustomCountdowns[0].TargetTime == "2027-01-02 08:05:00"
        && normalized.CustomCountdowns[0].DurationSeconds == 86400, "配置校验规范化目标时间并夹取时长");
    Check(normalized.CustomCountdowns[1].Mode == CountdownMode.Duration
        && normalized.CustomCountdowns[1].TargetTime == "", "非法目标时间回退为时长模式");
    Check(normalized.CustomCountdowns[2].Mode == CountdownMode.Duration
        && normalized.CustomCountdowns[2].TargetTime == "" && normalized.CustomCountdowns[2].DurationSeconds == 1,
        "时长模式清空目标时间并夹取时长下限");

    var pastSettings = new AppSettings
    {
        CustomCountdowns = new List<CustomCountdownConfig>
        {
            new() { Id = "p1", Title = "过去", Mode = CountdownMode.TargetTime, TargetTime = "2020-01-01 08:00:00", DurationSeconds = 60 },
        },
    };
    SettingsService.Normalize(pastSettings);
    Check(pastSettings.CustomCountdowns[0].Mode == CountdownMode.TargetTime
        && pastSettings.CustomCountdowns[0].TargetTime == "2020-01-01 08:00:00", "配置校验保留已过期的有效目标时间");
}

Console.WriteLine("== 今日记录与自动打卡：开启项同步与计数 ==");
{
    DateTime At(int month, int day, int hour = 12) => new(2027, month, day, hour, 0, 0, DateTimeKind.Local);

    var stats = new ActivityStats();
    var day = At(1, 1);
    var initial = stats.GetSummary(day);
    Check(initial.EyeCareCount == 0 && initial.SedentaryCount == 0 && initial.WaterCount == 0
        && initial.CountdownCount == 0 && initial.RequiredCount == 0 && initial.CompletedRequired == 0
        && !initial.CheckedIn && initial.Streak == 0, "初始摘要全为0且未达标");
    Check(!ActivityStats.IsGoalMet(null), "没有记录不算达标");

    var defaults = new[] { ReminderIds.EyeCare, ReminderIds.Sedentary, ReminderIds.Water };
    Check(stats.SyncRequired(day, defaults), "首次同步开启项返回变化");
    Check(!stats.SyncRequired(day, defaults.Concat(new[] { ReminderIds.EyeCare })), "相同开启项再次同步不返回变化");
    Check(stats.SyncRequired(day, new[] { ReminderIds.Water, "unknown", ReminderIds.Water }), "过滤未知与重复后检测到要求变化");
    Check(stats.Days.Single().RequiredIds.SequenceEqual(new[] { ReminderIds.Water }), "开启项要求写入当天记录");
    Check(stats.SyncRequired(day, new[] { ReminderIds.EyeCare, ReminderIds.Water }), "关闭部分提醒后要求更新");

    var counts = new ActivityStats();
    var first = At(1, 2);
    var second = At(1, 3);
    Check(counts.RecordReminder(ReminderIds.EyeCare, first), "记录护眼完成");
    Check(counts.RecordReminder(ReminderIds.EyeCare, first), "护眼再次完成继续累加");
    Check(counts.RecordReminder(ReminderIds.Sedentary, first), "记录久坐完成");
    Check(counts.RecordReminder(ReminderIds.Water, first), "记录喝水完成");
    Check(!counts.RecordReminder("unknown", first), "未知提醒编号不计入");
    counts.RecordCountdown(first);
    counts.RecordCountdown(first);
    var s1 = counts.GetSummary(first);
    Check(s1.EyeCareCount == 2 && s1.SedentaryCount == 1 && s1.WaterCount == 1 && s1.CountdownCount == 2,
        "三项提醒与倒计时分别计数");
    var s2 = counts.GetSummary(second);
    Check(s2.EyeCareCount == 0 && s2.SedentaryCount == 0 && s2.WaterCount == 0 && s2.CountdownCount == 0,
        "不同日期记录互不混淆");
}

Console.WriteLine("== 今日记录与自动打卡：达标与连续天数 ==");
{
    DateTime At(int month, int day, int hour = 12) => new(2027, month, day, hour, 0, 0, DateTimeKind.Local);
    var all = new[] { ReminderIds.EyeCare, ReminderIds.Sedentary, ReminderIds.Water };

    var stats = new ActivityStats();
    var day = At(1, 3);
    stats.SyncRequired(day, all);
    stats.RecordReminder(ReminderIds.EyeCare, day);
    stats.RecordReminder(ReminderIds.Sedentary, day);
    var partial = stats.GetSummary(day);
    Check(!partial.CheckedIn && partial.RequiredCount == 3 && partial.CompletedRequired == 2, "只完成2项未达标");
    stats.RecordCountdown(day);
    Check(!stats.GetSummary(day).CheckedIn && stats.GetSummary(day).CompletedRequired == 2, "倒计时不代替未完成的提醒");
    stats.RecordReminder(ReminderIds.Water, day);
    var done = stats.GetSummary(day);
    Check(done.CheckedIn && done.RequiredCount == 3 && done.CompletedRequired == 3 && done.Streak == 1,
        "三项各完成一次即达标并打卡");
    stats.RecordReminder(ReminderIds.EyeCare, day);
    Check(stats.GetSummary(day).CheckedIn && stats.GetSummary(day).EyeCareCount == 2, "达标后继续完成仍保持已打卡");

    var single = new ActivityStats();
    var singleDay = At(1, 4);
    single.SyncRequired(singleDay, new[] { ReminderIds.EyeCare });
    single.RecordReminder(ReminderIds.EyeCare, singleDay);
    Check(single.GetSummary(singleDay).CheckedIn && single.GetSummary(singleDay).RequiredCount == 1,
        "只开启护眼时完成一次即达标");

    var none = new ActivityStats();
    var noneDay = At(1, 5);
    none.SyncRequired(noneDay, Array.Empty<string>());
    none.RecordReminder(ReminderIds.EyeCare, noneDay);
    Check(!none.GetSummary(noneDay).CheckedIn && none.GetSummary(noneDay).RequiredCount == 0
        && !ActivityStats.IsGoalMet(none.Days[0]), "全部提醒关闭时不算达标");

    var streak = new ActivityStats();
    void CompleteDay(DateTime d)
    {
        streak.SyncRequired(d, all);
        foreach (var id in all) streak.RecordReminder(id, d);
    }
    CompleteDay(At(1, 1));
    CompleteDay(At(1, 2));
    CompleteDay(At(1, 3));
    Check(streak.GetSummary(At(1, 3)).Streak == 3, "连续3天达标显示连续3天");
    Check(streak.GetStreak(At(1, 4)) == 3, "今天未达标时保留截至昨天的连续天数");
    CompleteDay(At(1, 4));
    CompleteDay(At(1, 5));
    Check(streak.GetStreak(At(1, 5)) == 5, "连续5天达标");
    CompleteDay(At(1, 7));
    Check(streak.GetStreak(At(1, 7)) == 1, "中间缺一天后连续中断重新计数");
}

Console.WriteLine("== 今日记录与自动打卡：完成原因与数据校验 ==");
{
    Check(ActivityStats.IsCompletionReason(ReminderEndReason.Timeout)
        && ActivityStats.IsCompletionReason(ReminderEndReason.Completed),
        "自然结束与手动完成计入记录");
    Check(!ActivityStats.IsCompletionReason(ReminderEndReason.Snoozed)
        && !ActivityStats.IsCompletionReason(ReminderEndReason.Skipped)
        && !ActivityStats.IsCompletionReason(ReminderEndReason.Paused)
        && !ActivityStats.IsCompletionReason(ReminderEndReason.Disabled)
        && !ActivityStats.IsCompletionReason(ReminderEndReason.QuietHours),
        "稍后、跳过、暂停、关闭与免打扰不计入记录");

    var data = new StatsData
    {
        Days = new List<DailyRecord>
        {
            null!,
            new() { Date = "bad-date", EyeCareCount = 5 },
            new()
            {
                Date = "2027-02-01", EyeCareCount = 2, WaterCount = 1, CountdownCount = 1,
                RequiredIds = new() { ReminderIds.Water, ReminderIds.EyeCare, "junk" },
            },
            new()
            {
                Date = " 2027-02-01 ", EyeCareCount = 3, SedentaryCount = -2, WaterCount = -4,
                RequiredIds = new() { ReminderIds.EyeCare, ReminderIds.Water, ReminderIds.EyeCare },
            },
            new() { Date = "2027-01-31", EyeCareCount = 1, RequiredIds = new() { ReminderIds.Water } },
        },
    };
    var normalized = new ActivityStats(data);
    Check(normalized.Days.Count == 2, "剔除非法日期并合并重复日期");
    Check(normalized.Days[0].Date == "2027-02-01" && normalized.Days[1].Date == "2027-01-31", "日期按降序排列");
    var merged = normalized.Days[0];
    Check(merged.EyeCareCount == 5 && merged.WaterCount == 1 && merged.SedentaryCount == 0
        && merged.CountdownCount == 1, "重复日期计数累加且负计数归零");
    Check(merged.RequiredIds.SequenceEqual(new[] { ReminderIds.EyeCare, ReminderIds.Water }), "要求编号过滤未知项并合并去重");

    var many = new StatsData();
    var start = new DateTime(2026, 1, 1);
    for (var i = 1; i <= 405; i++)
    {
        many.Days.Add(new DailyRecord
        {
            Date = start.AddDays(i).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            EyeCareCount = 1,
        });
    }
    var capped = new ActivityStats(many);
    var expectedNewest = start.AddDays(405).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    var expectedOldest = start.AddDays(6).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    Check(capped.Days.Count == ActivityStats.MaxDays && capped.Days[0].Date == expectedNewest
        && capped.Days[^1].Date == expectedOldest, "最多保留最近400天");
}

Console.WriteLine("== 今日记录与自动打卡：统计文件读写 ==");
{
    var day = new DateTime(2027, 1, 6, 12, 0, 0, DateTimeKind.Local);
    var dir = Path.Combine(AppContext.BaseDirectory, "stats_roundtrip_test");
    if (Directory.Exists(dir)) Directory.Delete(dir, true);
    try
    {
        var service = new StatsService(dir);
        var all = new[] { ReminderIds.EyeCare, ReminderIds.Sedentary, ReminderIds.Water };
        service.Stats.SyncRequired(day, all);
        service.Stats.RecordReminder(ReminderIds.EyeCare, day);
        service.Stats.RecordCountdown(day);
        service.Save();
        Check(File.Exists(Path.Combine(dir, "stats.json")), "统计数据保存为 stats.json");

        var reloaded = new StatsService(dir);
        var summary = reloaded.Stats.GetSummary(day);
        Check(summary.EyeCareCount == 1 && summary.CountdownCount == 1 && summary.RequiredCount == 3
            && summary.CompletedRequired == 1 && !summary.CheckedIn, "统计保存后重新加载数据一致");

        File.WriteAllText(Path.Combine(dir, "stats.json"), "{broken json");
        var broken = new StatsService(dir);
        Check(broken.Stats.Days.Count == 0, "损坏的统计文件回退为空记录");
    }
    finally
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }
}

Console.WriteLine("== 版本更新：解析与比较 ==");
{
    Check(UpdateService.FormatVersion(new Version(1, 0, 0, 0)) == "1.0.0", "版本号格式化为三段");
    Check(UpdateService.ParseVersionTag("v1.2.3") == new Version(1, 2, 3), "解析带 v 前缀的标签");
    Check(UpdateService.ParseVersionTag("1.2.3-beta.1") == new Version(1, 2, 3), "解析带预发布后缀的标签");
    Check(UpdateService.ParseVersionTag("bad") is null && UpdateService.ParseVersionTag("") is null,
        "非法标签无法解析版本");
    Check(UpdateService.IsNewer(new Version(1, 2, 0), new Version(1, 0, 0)), "更高版本判定为新版");
    Check(!UpdateService.IsNewer(new Version(1, 0, 0), new Version(1, 0, 0, 0)), "同版本不算新版");
    Check(!UpdateService.IsNewer(new Version(1, 0, 0), new Version(1, 2, 0)), "更低版本不算新版");

    const string releaseJson = """
        {
          "tag_name": "v1.2.0",
          "name": "健康提醒 v1.2.0",
          "html_url": "https://github.com/Maiya0126/EyeCare/releases/tag/v1.2.0",
          "body": "更新说明",
          "draft": false,
          "prerelease": false,
          "assets": [
            { "name": "readme.txt", "browser_download_url": "https://example.com/readme.txt" },
            { "name": "EyeCare.exe", "browser_download_url": "https://example.com/EyeCare.exe" }
          ]
        }
        """;
    Check(UpdateService.TryParseLatestRelease(releaseJson, out var release) && release is not null,
        "解析 GitHub Release JSON");
    Check(release!.Version == new Version(1, 2, 0) && release.TagName == "v1.2.0"
        && release.HtmlUrl == "https://github.com/Maiya0126/EyeCare/releases/tag/v1.2.0"
        && release.DownloadUrl == "https://example.com/EyeCare.exe" && release.Notes == "更新说明",
        "Release 字段与 exe 下载地址正确");
    Check(!UpdateService.TryParseLatestRelease(releaseJson.Replace("\"prerelease\": false", "\"prerelease\": true"), out _),
        "预发布版本不作为更新");
    Check(!UpdateService.TryParseLatestRelease(releaseJson.Replace("\"draft\": false", "\"draft\": true"), out _),
        "草稿版本不作为更新");
    Check(!UpdateService.TryParseLatestRelease("{broken", out _), "损坏的 JSON 解析失败");
    Check(!UpdateService.TryParseLatestRelease("{\"tag_name\": \"nightly\"}", out _), "无法识别版本号的标签解析失败");

    var settings = new AppSettings { LastNotifiedUpdateVersion = "  " + new string('9', 50) + "  " };
    SettingsService.Normalize(settings);
    Check(settings.LastNotifiedUpdateVersion.Length == 40, "已提醒版本号去空白并限制长度");
    var nullSettings = new AppSettings { LastNotifiedUpdateVersion = null! };
    SettingsService.Normalize(nullSettings);
    Check(nullSettings.LastNotifiedUpdateVersion == "", "已提醒版本号为空时回退空字符串");
}

Console.WriteLine();
Console.WriteLine($"通过 {passed} 项，失败 {failures} 项");
return failures == 0 ? 0 : 1;
