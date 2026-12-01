using Starward.Core;
using Starward.Core.GameRecord;
using Starward.Core.GameRecord.Genshin.DailyNote;
using Starward.Core.GameRecord.StarRail.DailyNote;
using Starward.Core.GameRecord.ZZZ.DailyNote;
using System;
using System.Collections.Generic;

namespace Starward.Features.Widget;

internal sealed class WidgetCardModel
{

    public string GameBiz { get; set; } = "";

    public long Uid { get; set; }

    public string Nickname { get; set; } = "";

    public int Level { get; set; }

    public string Region { get; set; } = "";

    public int Stamina { get; set; }

    public int StaminaMax { get; set; }

    public bool IsFull { get; set; }

    public string RefillTime { get; set; } = "";

    public int RefillDays { get; set; }

    public string UpdatedAt { get; set; } = "";

    public List<WidgetNoteRow> Notes { get; } = [];



    public static WidgetCardModel FromRole(GameRecordRole role)
    {
        return new WidgetCardModel
        {
            GameBiz = role.GameBiz,
            Uid = role.Uid,
            Nickname = string.IsNullOrWhiteSpace(role.Nickname) ? role.Uid.ToString() : role.Nickname,
            Level = role.Level,
            Region = string.IsNullOrWhiteSpace(role.RegionName) ? role.Region : role.RegionName,
            UpdatedAt = DateTime.Now.ToString("HH:mm"),
        };
    }

}



internal sealed class WidgetNoteRow
{

    public required string IconKey { get; init; }

    public required string Label { get; init; }

    public required string Value { get; init; }

    public bool Numeric { get; init; }

    public string Color { get; init; } = "default";

}



internal static class WidgetCardBuilder
{

    private static string Pair(int current, int max) => $"{current}/{max}";


    private static int DaysUntil(DateTime date) => Math.Max(0, (date.Date - DateTime.Now.Date).Days);


    private static WidgetNoteRow Note(string iconKey, string label, string value, bool numeric = false, string color = "default")
    {
        return new WidgetNoteRow
        {
            IconKey = iconKey,
            Label = label,
            Value = value,
            Numeric = numeric,
            Color = color,
        };
    }



    public static WidgetCardModel Build(GameWidgetDefinition definition, GameRecordRole role, object dailyNote)
    {
        return dailyNote switch
        {
            GenshinDailyNote genshin when definition.Game is GameBiz.hk4e => BuildGenshin(role, genshin),
            StarRailDailyNote starRail when definition.Game is GameBiz.hkrpg => BuildStarRail(role, starRail),
            ZZZDailyNote zzz when definition.Game is GameBiz.nap => BuildZzz(role, zzz),
            _ => throw new NotSupportedException($"Daily note type '{dailyNote.GetType().Name}' is not supported by '{definition.Key}'."),
        };
    }



    private static WidgetCardModel BuildGenshin(GameRecordRole role, GenshinDailyNote note)
    {
        WidgetCardModel model = WidgetCardModel.FromRole(role);
        model.Stamina = note.CurrentResin;
        model.StaminaMax = note.MaxResin;
        model.IsFull = note.ResinFull;
        model.RefillTime = note.ResinFullTime.ToString("HH:mm");
        model.RefillDays = note.ResinFull ? 0 : DaysUntil(note.ResinFullTime);

        bool dailyPending = !note.IsExtraTaskRewardReceived || note.FinishedTaskNum < note.TotalTaskNum;
        model.Notes.Add(Note("daily", dailyPending ? Lang.DailyNoteButton_Genshin_DailyCommission : "", dailyPending ? Pair(note.FinishedTaskNum, note.TotalTaskNum) : Lang.Widget_DailyCommissionComplete, numeric: dailyPending, color: dailyPending ? "warning" : "default"));
        model.Notes.Add(Note("realm", Lang.DailyNoteButton_Genshin_RealmCurrency, Pair(note.CurrentHomeCoin, note.MaxHomeCoin), numeric: true, color: note.MaxHomeCoin > 0 && note.CurrentHomeCoin >= note.MaxHomeCoin ? "good" : "default"));

        if (note.Transformer is not null)
        {
            bool ready = note.Transformer.RecoveryTime?.Reached ?? false;
            model.Notes.Add(Note("device", Lang.Widget_ParametricTransformer, ready ? Lang.Widget_Ready : Lang.Widget_CoolingDown));
        }

        model.Notes.Add(Note("weekly", Lang.Widget_WeeklyBossDiscounts, Pair(note.RemainResinDiscountNum, note.ResinDiscountNumLimit), numeric: true));
        model.Notes.Add(Note("dispatch", Lang.DailyNoteButton_Genshin_Expedition, Pair(note.CurrentExpeditionNum, note.MaxExpeditionNum), numeric: true));
        return model;
    }



    private static WidgetCardModel BuildStarRail(GameRecordRole role, StarRailDailyNote note)
    {
        WidgetCardModel model = WidgetCardModel.FromRole(role);
        model.Stamina = note.CurrentStamina;
        model.StaminaMax = note.MaxStamina;
        model.IsFull = note.IsStaminaFull;
        DateTime fullTime = note.StaminaFullTime.LocalDateTime;
        model.RefillTime = fullTime == default ? "" : fullTime.ToString("HH:mm");
        model.RefillDays = note.IsStaminaFull ? 0 : DaysUntil(fullTime);

        model.Notes.Add(Note("training", Lang.DailyNoteButton_StarRail_DailyTraining, Pair(note.CurrentTrainScore, note.MaxTrainScore), numeric: true, color: note.CurrentTrainScore < note.MaxTrainScore ? "warning" : "default"));
        model.Notes.Add(Note("periodic", Lang.DailyNoteButton_StarRail_AccumulatedPoints, Pair(note.PeriodScore, note.PeriodMaxScore), numeric: true));
        model.Notes.Add(Note("echo", Lang.DailyNoteButton_StarRail_EchoOfWar, Pair(note.WeeklyCocoonCnt, note.WeeklyCocoonLimit), numeric: true));
        model.Notes.Add(Note("backup", Lang.Widget_ReservePower, note.CurrentReserveStamina.ToString(), numeric: true));
        return model;
    }



    private static WidgetCardModel BuildZzz(GameRecordRole role, ZZZDailyNote note)
    {
        WidgetCardModel model = WidgetCardModel.FromRole(role);
        if (note.Energy is { Progress: { } energy })
        {
            model.Stamina = energy.Current;
            model.StaminaMax = energy.Max;
            model.IsFull = note.Energy.IsFull;
            model.RefillTime = $"{note.Energy.Hour:D2}:{note.Energy.Minute:D2}";
            model.RefillDays = note.Energy.IsFull ? 0 : note.Energy.TomorrowRecovery ? 1 : 0;
        }

        if (note.MemberCard is { IsOpen: true } memberCard)
        {
            model.Notes.Add(Note("survey", Lang.Widget_Membership, memberCard.PolychromesClaimed ? Lang.Widget_Claimed : Lang.Widget_Unclaimed, color: memberCard.PolychromesClaimed ? "default" : "warning"));
        }

        if (note.Vitality is { } vitality)
        {
            model.Notes.Add(Note("active", Lang.DailyNoteButton_ZZZ_EngagementToday, Pair(vitality.Current, vitality.Max), numeric: true, color: vitality.Current < vitality.Max ? "warning" : "default"));
        }

        if (note.IsCardSignDone)
        {
            model.Notes.Add(Note("blindbox", Lang.Widget_BlindBox, Lang.DailyNoteButton_ZZZ_Complete));
        }
        else if (note.IsCardSignNo)
        {
            model.Notes.Add(Note("blindbox", Lang.Widget_BlindBox, Lang.DailyNoteButton_ZZZ_Incomplete, color: "warning"));
        }

        if (note.VhsSale is { } vhs)
        {
            if (vhs.IsSaleStateNo)
            {
                model.Notes.Add(Note("vhs", Lang.Widget_VideoStore, Lang.DailyNoteButton_ZZZ_WaitingToOpen));
            }
            else if (vhs.IsSaleStateDoing)
            {
                model.Notes.Add(Note("vhs", Lang.Widget_VideoStore, Lang.DailyNoteButton_ZZZ_CurrentlyOpen));
            }
            else if (vhs.IsSaleStateDone)
            {
                model.Notes.Add(Note("vhs", Lang.Widget_VideoStore, Lang.DailyNoteButton_ZZZ_RevenueAvailable, color: "warning"));
            }
        }

        if (note.BountyCommission is { } bounty)
        {
            model.Notes.Add(Note("bounty", Lang.Widget_Bounty, Pair(bounty.Num, bounty.Total), numeric: true));
        }

        if (note.WeeklyTask is { } weekly)
        {
            model.Notes.Add(Note("weekly", Lang.Widget_RiduWeekly, Pair(weekly.CurPoint, weekly.MaxPoint), numeric: true));
        }
        return model;
    }

}
