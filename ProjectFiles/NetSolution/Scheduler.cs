#region Using directives
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UAManagedCore;
using OpcUa = UAManagedCore.OpcUa;
using FTOptix.UI;
using FTOptix.HMIProject;
using FTOptix.NativeUI;
using FTOptix.Retentivity;
using FTOptix.CoreBase;
using FTOptix.Core;
using FTOptix.NetLogic;
using FTOptix.SQLiteStore;
using FTOptix.Store;
using FTOptix.DataLogger;
#endregion

/// <summary>
/// Scheduler logic for managing work time slots across any day of the year.
/// Time slots are stored in an FTOptix Store database.
/// </summary>
public class Scheduler : BaseNetLogic
{
    private IUANode store;
    private const string TABLE_NAME = "SchedulerTimeSlots";

    public override void Start()
    {
        store = LogicObject.GetAlias("SchedulerStore");
        if (store == null)
        {
            Log.Warning("Scheduler", "SchedulerStore alias not configured. Database operations will fail.");
            return;
        }
    }

    public override void Stop()
    {
        // Cleanup if needed
    }


    #region Month/Days Information

    /// <summary>
    /// Gets all days information for a specific month and year.
    /// Returns an array of DayInfo objects containing day name, day number, month name, month number, and year.
    /// </summary>
    /// <param name="month">Month number (1-12)</param>
    /// <param name="year">Year (e.g., 2026)</param>
    /// <returns>Array of day information</returns>
    [ExportMethod]
    public void GetMonthDays(int month, int year, out string[] dayNames, out int[] dayNumbers,
                             out string monthName, out int monthNumber, out int yearOut, out int totalDays)
    {
        try
        {
            // Validate inputs
            if (month < 1 || month > 12)
            {
                Log.Error("Scheduler", "Invalid month. Must be between 1 and 12.");
                dayNames = Array.Empty<string>();
                dayNumbers = Array.Empty<int>();
                monthName = string.Empty;
                monthNumber = 0;
                yearOut = 0;
                totalDays = 0;
                return;
            }

            int daysInMonth = DateTime.DaysInMonth(year, month);
            dayNames = new string[daysInMonth];
            dayNumbers = new int[daysInMonth];

            CultureInfo culture = CultureInfo.CurrentCulture;
            DateTimeFormatInfo dateInfo = culture.DateTimeFormat;

            monthName = dateInfo.GetMonthName(month);
            monthNumber = month;
            yearOut = year;
            totalDays = daysInMonth;

            for (int day = 1; day <= daysInMonth; day++)
            {
                DateTime date = new DateTime(year, month, day);
                dayNames[day - 1] = dateInfo.GetDayName(date.DayOfWeek);
                dayNumbers[day - 1] = day;
            }

            Log.Info("Scheduler", $"Retrieved {daysInMonth} days for {monthName} {year}");
        }
        catch (Exception ex)
        {
            Log.Error("Scheduler", $"Error getting month days: {ex.Message}");
            dayNames = Array.Empty<string>();
            dayNumbers = Array.Empty<int>();
            monthName = string.Empty;
            monthNumber = 0;
            yearOut = 0;
            totalDays = 0;
        }
    }

    /// <summary>
    /// Gets detailed day information for UI building.
    /// Returns arrays where each index corresponds to a day.
    /// dayOfWeekNumbers: 0=Sunday, 1=Monday, ..., 6=Saturday
    /// </summary>
    [ExportMethod]
    public void GetMonthDaysDetailed(int month, int year,
                                      out string[] dayNames, out int[] dayNumbers,
                                      out string monthName, out int monthNumber,
                                      out int yearOut, out int[] dayOfWeekNumbers, out int totalDays)
    {
        try
        {
            if (month < 1 || month > 12)
            {
                Log.Error("Scheduler", "Invalid month. Must be between 1 and 12.");
                dayNames = Array.Empty<string>();
                dayNumbers = Array.Empty<int>();
                monthName = string.Empty;
                monthNumber = 0;
                yearOut = 0;
                dayOfWeekNumbers = Array.Empty<int>();
                totalDays = 0;
                return;
            }

            int daysInMonth = DateTime.DaysInMonth(year, month);
            dayNames = new string[daysInMonth];
            dayNumbers = new int[daysInMonth];
            dayOfWeekNumbers = new int[daysInMonth];

            CultureInfo culture = CultureInfo.CurrentCulture;
            DateTimeFormatInfo dateInfo = culture.DateTimeFormat;

            monthName = dateInfo.GetMonthName(month);
            monthNumber = month;
            yearOut = year;
            totalDays = daysInMonth;

            for (int day = 1; day <= daysInMonth; day++)
            {
                DateTime date = new DateTime(year, month, day);
                int index = day - 1;

                dayNames[index] = dateInfo.GetDayName(date.DayOfWeek);
                dayNumbers[index] = day;
                dayOfWeekNumbers[index] = (int)date.DayOfWeek;
            }

            Log.Info("Scheduler", $"Retrieved detailed info for {daysInMonth} days of {monthName} {year}");
        }
        catch (Exception ex)
        {
            Log.Error("Scheduler", $"Error getting detailed month days: {ex.Message}");
            dayNames = Array.Empty<string>();
            dayNumbers = Array.Empty<int>();
            monthName = string.Empty;
            monthNumber = 0;
            yearOut = 0;
            dayOfWeekNumbers = Array.Empty<int>();
            totalDays = 0;
        }
    }

    /// <summary>
    /// Gets the first day of week offset for calendar grid layout.
    /// Returns which column (0-6) the first day of the month should start.
    /// </summary>
    [ExportMethod]
    public void GetFirstDayOffset(int month, int year, out int offset)
    {
        try
        {
            DateTime firstDay = new DateTime(year, month, 1);
            offset = (int)firstDay.DayOfWeek; // 0 = Sunday, 6 = Saturday
        }
        catch (Exception ex)
        {
            Log.Error("Scheduler", $"Error getting first day offset: {ex.Message}");
            offset = 0;
        }
    }

    #endregion

    #region Time Slot Management

    /// <summary>
    /// Saves time slots for a range of days.
    /// </summary>
    /// <param name="startDate">Start date of the range</param>
    /// <param name="endDate">End date of the range</param>
    /// <param name="timeSlots">Array of time slots in format "HH:mm-HH:mm" (e.g., "08:00-12:00,13:00-17:00")</param>
    /// <param name="ignoreWeekend">If true, skips Saturdays and Sundays</param>
    [ExportMethod]
    public void SaveTimeSlots(DateTime startDate, DateTime endDate,
                              string timeSlots, bool ignoreWeekend, out bool success, out string message)
    {
        success = false;
        message = string.Empty;

        try
        {

            // Parse time slots
            var slots = ParseTimeSlots(timeSlots);
            if (slots == null || slots.Count == 0)
            {
                message = "No valid time slots provided";
                return;
            }

            // Validate time slots don't overlap
            if (!ValidateNoOverlap(slots, out string overlapMessage))
            {
                message = overlapMessage;
                return;
            }

            // Normalize dates to midnight
            startDate = startDate.Date;
            endDate = endDate.Date;

            if (endDate < startDate)
            {
                message = "End date must be after or equal to start date";
                return;
            }

            var storeObject = (Store)store;
            int slotsAdded = 0;
            int daysProcessed = 0;

            // Iterate through each day in the range (compare Date portion explicitly to ensure last day is included)
            for (DateTime date = startDate; date.Date <= endDate.Date; date = date.AddDays(1))
            {
                // Skip weekends if ignoreWeekend is true
                if (ignoreWeekend && (date.DayOfWeek == DayOfWeek.Saturday || date.DayOfWeek == DayOfWeek.Sunday))
                {
                    continue;
                }

                DateTime dateAtMidnight = date.Date; // Ensure it's at midnight
                string dateForDisplay = date.ToString("yyyy-MM-dd");

                foreach (var slot in slots)
                {
                    // Check if this slot overlaps with existing slots for this day
                    if (CheckOverlapWithExisting(storeObject, dateAtMidnight, slot.StartTime, slot.EndTime))
                    {
                        message = $"Time slot {slot.StartTime}-{slot.EndTime} overlaps with existing slot on {dateForDisplay}";
                        return;
                    }
                }

                // Insert all slots for this day
                // var table = storeObject.Tables.Get<Table>(TABLE_NAME);
                
                string[] columns = { "Date", "StartTime", "EndTime" };
                
                foreach (var slot in slots)
                {
                    // Check if this exact slot already exists for this day (skip duplicates)
                    if (CheckSlotExists(storeObject, dateAtMidnight, slot.StartTime, slot.EndTime))
                    {
                        Log.Info("Scheduler", $"Skipping duplicate slot {slot.StartTime}-{slot.EndTime} on {dateForDisplay}");
                        continue;
                    }

                    var values = new object[1, 3];
                    values[0, 0] = dateAtMidnight;
                    values[0, 1] = slot.StartTime;
                    values[0, 2] = slot.EndTime;
                    storeObject.Insert(TABLE_NAME, columns, values);
                    // table.Insert(columns, values);
                    slotsAdded++;
                }
                daysProcessed++;
            }

            success = true;
            string weekendInfo = ignoreWeekend ? " (weekends excluded)" : "";
            message = $"Successfully saved {slotsAdded} time slot(s) for {daysProcessed} day(s){weekendInfo}";
            Log.Info("Scheduler", message);
        }
        catch (Exception ex)
        {
            message = $"Error saving time slots: {ex.Message}";
            Log.Error("Scheduler", message);
        }
    }

    /// <summary>
    /// Saves time slots for a single day.
    /// </summary>
    [ExportMethod]
    public void SaveTimeSlotsForDay(int day, int month, int year, string timeSlots,
                                     out bool success, out string message)
    {
        DateTime date = new DateTime(year, month, day);
        SaveTimeSlots(date, date, timeSlots, false, out success, out message);
    }

    /// <summary>
    /// Gets all time slots for a specific day.
    /// </summary>
    [ExportMethod]
    public void GetTimeSlotsForDay(int day, int month, int year,
                                    out string[] startTimes, out string[] endTimes, out int slotCount)
    {
        startTimes = Array.Empty<string>();
        endTimes = Array.Empty<string>();
        slotCount = 0;

        try
        {
            DateTime dateAtMidnight = new DateTime(year, month, day);
            string dateTimeStr = FormatDateTimeForQuery(dateAtMidnight);
            var storeObject = (Store)store;

            string query = $@"SELECT StartTime, EndTime FROM ""{TABLE_NAME}"" WHERE Date = {dateTimeStr} ORDER BY StartTime";

            object[,] resultSet;
            string[] header;
            storeObject.Query(query, out header, out resultSet);

            if (resultSet != null && resultSet.GetLength(0) > 0)
            {
                slotCount = resultSet.GetLength(0);
                startTimes = new string[slotCount];
                endTimes = new string[slotCount];

                for (int i = 0; i < slotCount; i++)
                {
                    startTimes[i] = resultSet[i, 0]?.ToString() ?? "";
                    endTimes[i] = resultSet[i, 1]?.ToString() ?? "";
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Scheduler", $"Error getting time slots: {ex.Message}");
        }
    }

    /// <summary>
    /// Gets all time slots for a specific month (useful for calendar view).
    /// Returns a dictionary-like structure with dates and their time slots.
    /// </summary>
    [ExportMethod]
    public void GetTimeSlotsForMonth(int month, int year, out string[] dates,
                                      out string[] allSlots, out int dayCount)
    {
        dates = Array.Empty<string>();
        allSlots = Array.Empty<string>();
        dayCount = 0;

        try
        {

            var storeObject = (Store)store;

            // Get first and last day of the month
            DateTime monthStart = new DateTime(year, month, 1);
            DateTime monthEnd = new DateTime(year, month, DateTime.DaysInMonth(year, month));
            string monthStartStr = FormatDateTimeForQuery(monthStart);
            string monthEndStr = FormatDateTimeForQuery(monthEnd);

            string query = $@"
                SELECT Date, StartTime, EndTime 
                FROM ""{TABLE_NAME}"" 
                WHERE Date >= {monthStartStr} AND Date <= {monthEndStr}
                ORDER BY Date, StartTime";

            object[,] resultSet;
            string[] header;
            storeObject.Query(query, out header, out resultSet);

            if (resultSet != null && resultSet.GetLength(0) > 0)
            {
                // Group by date
                var groupedSlots = new Dictionary<string, List<string>>();

                for (int i = 0; i < resultSet.GetLength(0); i++)
                {
                    // Date comes back as DateTime, convert to string for grouping
                    string date = FormatDateFromResult(resultSet[i, 0]);
                    string start = resultSet[i, 1]?.ToString() ?? "";
                    string end = resultSet[i, 2]?.ToString() ?? "";

                    if (!groupedSlots.ContainsKey(date))
                    {
                        groupedSlots[date] = new List<string>();
                    }
                    groupedSlots[date].Add($"{start}-{end}");
                }

                dayCount = groupedSlots.Count;
                dates = new string[dayCount];
                allSlots = new string[dayCount];

                int index = 0;
                foreach (var kvp in groupedSlots)
                {
                    dates[index] = kvp.Key;
                    allSlots[index] = string.Join(",", kvp.Value);
                    index++;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Scheduler", $"Error getting monthly time slots: {ex.Message}");
        }
    }

    /// <summary>
    /// Checks if a specific day has any time slots scheduled.
    /// </summary>
    [ExportMethod]
    public void HasTimeSlots(int day, int month, int year, out bool hasSlots)
    {
        hasSlots = false;

        try
        {

            DateTime dateAtMidnight = new DateTime(year, month, day);
            string dateTimeStr = FormatDateTimeForQuery(dateAtMidnight);
            var storeObject = (Store)store;

            string query = $@"SELECT COUNT(*) FROM ""{TABLE_NAME}"" WHERE Date = {dateTimeStr}";

            object[,] resultSet;
            string[] header;
            storeObject.Query(query, out header, out resultSet);

            if (resultSet != null && resultSet.GetLength(0) > 0)
            {
                int count = Convert.ToInt32(resultSet[0, 0]);
                hasSlots = count > 0;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Scheduler", $"Error checking time slots: {ex.Message}");
        }
    }

    #endregion

    #region Clear Operations

    /// <summary>
    /// Clears all time slots for a specific day.
    /// </summary>
    [ExportMethod]
    public void ClearDay(int day, int month, int year, out bool success, out string message)
    {
        success = false;
        message = string.Empty;

        try
        {

            DateTime dateAtMidnight = new DateTime(year, month, day);
            string dateTimeStr = FormatDateTimeForQuery(dateAtMidnight);
            string dateForDisplay = dateAtMidnight.ToString("yyyy-MM-dd");
            var storeObject = (Store)store;

            string deleteQuery = $@"DELETE FROM ""{TABLE_NAME}"" WHERE Date = {dateTimeStr}";

            object[,] resultSet;
            string[] header;
            storeObject.Query(deleteQuery, out header, out resultSet);

            success = true;
            message = $"Cleared all time slots for {dateForDisplay}";
            Log.Info("Scheduler", message);
        }
        catch (Exception ex)
        {
            message = $"Error clearing day: {ex.Message}";
            Log.Error("Scheduler", message);
        }
    }

    /// <summary>
    /// Clears all time slots for a range of days.
    /// </summary>
    [ExportMethod]
    public void ClearDays(DateTime startDate, DateTime endDate,
                          out bool success, out string message)
    {
        success = false;
        message = string.Empty;

        try
        {
            // Normalize start date to beginning of day (midnight)
            startDate = startDate.Date;
            // Normalize end date to end of day (23:59:59.9999999)
            endDate = endDate.Date.AddDays(1).AddTicks(-1);

            if (endDate < startDate)
            {
                message = "End date must be after or equal to start date";
                return;
            }

            string startDateDisplay = startDate.ToString("yyyy-MM-dd");
            string endDateDisplay = endDate.Date.ToString("yyyy-MM-dd");
            string startDateTimeStr = FormatDateTimeForQuery(startDate);
            string endDateTimeStr = FormatDateTimeForQuery(endDate);
            var storeObject = (Store)store;

            string deleteQuery = $@"DELETE FROM ""{TABLE_NAME}"" WHERE Date >= {startDateTimeStr} AND Date <= {endDateTimeStr}";

            object[,] resultSet;
            string[] header;
            storeObject.Query(deleteQuery, out header, out resultSet);

            success = true;
            int dayCount = (endDate.Date - startDate.Date).Days + 1;
            message = $"Cleared all time slots from {startDateDisplay} to {endDateDisplay} ({dayCount} days)";
            Log.Info("Scheduler", message);
        }
        catch (Exception ex)
        {
            message = $"Error clearing days: {ex.Message}";
            Log.Error("Scheduler", message);
        }
    }

    /// <summary>
    /// Clears all time slots for an entire month.
    /// </summary>
    [ExportMethod]
    public void ClearMonth(int month, int year, out bool success, out string message)
    {
        success = false;
        message = string.Empty;

        try
        {

            var storeObject = (Store)store;

            // Get first and last day of the month
            DateTime monthStart = new DateTime(year, month, 1);
            DateTime monthEnd = new DateTime(year, month, DateTime.DaysInMonth(year, month));
            string monthStartStr = FormatDateTimeForQuery(monthStart);
            string monthEndStr = FormatDateTimeForQuery(monthEnd);

            string deleteQuery = $@"DELETE FROM ""{TABLE_NAME}"" WHERE Date >= {monthStartStr} AND Date <= {monthEndStr}";

            object[,] resultSet;
            string[] header;
            storeObject.Query(deleteQuery, out header, out resultSet);

            success = true;
            CultureInfo culture = CultureInfo.CurrentCulture;
            string monthNameStr = culture.DateTimeFormat.GetMonthName(month);
            message = $"Cleared all time slots for {monthNameStr} {year}";
            Log.Info("Scheduler", message);
        }
        catch (Exception ex)
        {
            message = $"Error clearing month: {ex.Message}";
            Log.Error("Scheduler", message);
        }
    }

    /// <summary>
    /// Clears a specific time slot from a day.
    /// </summary>
    [ExportMethod]
    public void ClearTimeSlot(int day, int month, int year, string startTime, string endTime,
                               out bool success, out string message)
    {
        success = false;
        message = string.Empty;

        try
        {

            DateTime dateAtMidnight = new DateTime(year, month, day);
            string dateTimeStr = FormatDateTimeForQuery(dateAtMidnight);
            string dateForDisplay = dateAtMidnight.ToString("yyyy-MM-dd");
            var storeObject = (Store)store;

            string deleteQuery = $@"DELETE FROM ""{TABLE_NAME}"" 
                                    WHERE Date = {dateTimeStr} 
                                    AND StartTime = '{startTime}' 
                                    AND EndTime = '{endTime}'";

            object[,] resultSet;
            string[] header;
            storeObject.Query(deleteQuery, out header, out resultSet);

            success = true;
            message = $"Cleared time slot {startTime}-{endTime} for {dateForDisplay}";
            Log.Info("Scheduler", message);
        }
        catch (Exception ex)
        {
            message = $"Error clearing time slot: {ex.Message}";
            Log.Error("Scheduler", message);
        }
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// Formats a DateTime for use in SQL queries (FTOptix SQLite format).
    /// Returns format: '2026-01-15T00:00:00'
    /// </summary>
    private string FormatDateTimeForQuery(DateTime date)
    {
        // FTOptix SQLite stores DateTime in ISO 8601 format without timezone suffix
        return $"'{date:yyyy-MM-ddTHH:mm:ss}'";
    }

    /// <summary>
    /// Generates a SELECT query string to retrieve all time slots for a specific month and year.
    /// Also outputs the first and last day of the month.
    /// </summary>
    /// <param name="month">Month number (1-12)</param>
    /// <param name="year">Year (e.g., 2026)</param>
    /// <param name="query">The formatted SELECT query string</param>
    /// <param name="firstDayOfMonth">The first day of the month</param>
    /// <param name="lastDayOfMonth">The last day of the month</param>
    
    [ExportMethod]
    public void GenerateMonthQuery(int month, int year, out string query, out DateTime firstDayOfMonth, out DateTime lastDayOfMonth)
    {
        firstDayOfMonth = new DateTime(year, month, 1);
        lastDayOfMonth = new DateTime(year, month, DateTime.DaysInMonth(year, month));
        query = GetMonthTimeSlotsQuery(month, year);
    }

    private string GetMonthTimeSlotsQuery(int month, int year)
    {
        DateTime monthStart = new DateTime(year, month, 1);
        DateTime monthEnd = new DateTime(year, month, DateTime.DaysInMonth(year, month));
        string monthStartStr = FormatDateTimeForQuery(monthStart);
        string monthEndStr = FormatDateTimeForQuery(monthEnd);

        return $@"SELECT Date, StartTime, EndTime FROM ""{TABLE_NAME}"" WHERE Date >= {monthStartStr} AND Date <= {monthEndStr} ORDER BY Date, StartTime";
    }

    /// <summary>
    /// Converts a DateTime result from the database back to a display string (yyyy-MM-dd).
    /// </summary>
    private string FormatDateFromResult(object dateValue)
    {
        if (dateValue == null)
            return "";

        if (dateValue is DateTime dt)
            return dt.ToString("yyyy-MM-dd");

        // Try to parse if it's a string
        if (DateTime.TryParse(dateValue.ToString(), out DateTime parsed))
            return parsed.ToString("yyyy-MM-dd");

        return dateValue.ToString() ?? "";
    }

    /// <summary>
    /// Represents a time slot with start and end times.
    /// </summary>
    private class TimeSlot
    {
        public string StartTime { get; set; }
        public string EndTime { get; set; }
        public TimeSpan StartTimeSpan { get; set; }
        public TimeSpan EndTimeSpan { get; set; }
    }

    /// <summary>
    /// Parses a comma-separated string of time slots.
    /// Format: "08:00-12:00,13:00-17:00"
    /// </summary>
    private List<TimeSlot> ParseTimeSlots(string timeSlots)
    {
        var result = new List<TimeSlot>();

        if (string.IsNullOrWhiteSpace(timeSlots))
            return result;

        string[] slots = timeSlots.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (string slot in slots)
        {
            string[] times = slot.Trim().Split('-');
            if (times.Length == 2)
            {
                if (TimeSpan.TryParse(times[0].Trim(), out TimeSpan startTime) &&
                    TimeSpan.TryParse(times[1].Trim(), out TimeSpan endTime))
                {
                    if (endTime > startTime)
                    {
                        result.Add(new TimeSlot
                        {
                            StartTime = times[0].Trim(),
                            EndTime = times[1].Trim(),
                            StartTimeSpan = startTime,
                            EndTimeSpan = endTime
                        });
                    }
                    else
                    {
                        Log.Warning("Scheduler", $"Invalid time slot: {slot} - End time must be after start time");
                    }
                }
                else
                {
                    Log.Warning("Scheduler", $"Invalid time format in slot: {slot}");
                }
            }
            else
            {
                Log.Warning("Scheduler", $"Invalid slot format: {slot}. Expected format: HH:mm-HH:mm");
            }
        }

        return result;
    }

    /// <summary>
    /// Validates that time slots in the list don't overlap with each other.
    /// </summary>
    private bool ValidateNoOverlap(List<TimeSlot> slots, out string message)
    {
        message = string.Empty;

        // Sort by start time
        var sortedSlots = slots.OrderBy(s => s.StartTimeSpan).ToList();

        for (int i = 0; i < sortedSlots.Count - 1; i++)
        {
            var current = sortedSlots[i];
            var next = sortedSlots[i + 1];

            // Check if current slot's end time overlaps with next slot's start time
            if (current.EndTimeSpan > next.StartTimeSpan)
            {
                message = $"Time slots overlap: {current.StartTime}-{current.EndTime} and {next.StartTime}-{next.EndTime}";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Checks if a new time slot overlaps with existing slots in the database for a specific date.
    /// </summary>
    private bool CheckOverlapWithExisting(Store storeObject, DateTime date, string newStartTime, string newEndTime)
    {
        try
        {
            string dateTimeStr = FormatDateTimeForQuery(date);
            string query = $@"SELECT StartTime, EndTime FROM ""{TABLE_NAME}"" WHERE Date = {dateTimeStr}";

            object[,] resultSet;
            string[] header;
            storeObject.Query(query, out header, out resultSet);

            if (resultSet == null || resultSet.GetLength(0) == 0)
                return false;

            TimeSpan newStart = TimeSpan.Parse(newStartTime);
            TimeSpan newEnd = TimeSpan.Parse(newEndTime);

            for (int i = 0; i < resultSet.GetLength(0); i++)
            {
                string existingStartStr = resultSet[i, 0]?.ToString() ?? "";
                string existingEndStr = resultSet[i, 1]?.ToString() ?? "";

                if (TimeSpan.TryParse(existingStartStr, out TimeSpan existingStart) &&
                    TimeSpan.TryParse(existingEndStr, out TimeSpan existingEnd))
                {
                    // Check for overlap: two ranges overlap if one starts before the other ends
                    // and ends after the other starts
                    if (newStart < existingEnd && newEnd > existingStart)
                    {
                        return true; // Overlap detected
                    }
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            Log.Error("Scheduler", $"Error checking overlap: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Checks if an exact time slot already exists in the database for a specific date.
    /// Uses date range comparison to handle different DateTime storage formats.
    /// </summary>
    private bool CheckSlotExists(Store storeObject, DateTime date, string startTime, string endTime)
    {
        try
        {
            // Use date range to match the entire day (handles different DateTime storage formats)
            DateTime dayStart = date.Date;
            DateTime dayEnd = dayStart.AddDays(1).AddTicks(-1);
            string dayStartStr = FormatDateTimeForQuery(dayStart);
            string dayEndStr = FormatDateTimeForQuery(dayEnd);
            
            // Normalize time strings to ensure consistent comparison
            string normalizedStartTime = NormalizeTimeString(startTime);
            string normalizedEndTime = NormalizeTimeString(endTime);
            
            string query = $@"SELECT StartTime, EndTime FROM ""{TABLE_NAME}"" WHERE Date >= {dayStartStr} AND Date <= {dayEndStr}";

            object[,] resultSet;
            string[] header;
            storeObject.Query(query, out header, out resultSet);

            if (resultSet == null || resultSet.GetLength(0) == 0)
                return false;

            // Check each existing slot for exact match
            for (int i = 0; i < resultSet.GetLength(0); i++)
            {
                string existingStartStr = NormalizeTimeString(resultSet[i, 0]?.ToString() ?? "");
                string existingEndStr = NormalizeTimeString(resultSet[i, 1]?.ToString() ?? "");

                if (existingStartStr == normalizedStartTime && existingEndStr == normalizedEndTime)
                {
                    return true; // Exact slot exists
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            Log.Error("Scheduler", $"Error checking slot existence: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Normalizes a time string to HH:mm format for consistent comparison.
    /// </summary>
    private string NormalizeTimeString(string timeStr)
    {
        if (string.IsNullOrWhiteSpace(timeStr))
            return "";

        if (TimeSpan.TryParse(timeStr.Trim(), out TimeSpan time))
        {
            return time.ToString(@"hh\:mm");
        }

        return timeStr.Trim();
    }

    #endregion

    #region Utility Methods

    /// <summary>
    /// Gets all scheduled days for a year (useful for yearly overview).
    /// </summary>
    [ExportMethod]
    public void GetScheduledDaysForYear(int year, out string[] scheduledDates, out int count)
    {
        scheduledDates = Array.Empty<string>();
        count = 0;

        try
        {
            var storeObject = (Store)store;

            // Get first and last day of the year
            DateTime yearStart = new DateTime(year, 1, 1);
            DateTime yearEnd = new DateTime(year, 12, 31);
            string yearStartStr = FormatDateTimeForQuery(yearStart);
            string yearEndStr = FormatDateTimeForQuery(yearEnd);

            string query = $@"SELECT DISTINCT Date FROM ""{TABLE_NAME}"" WHERE Date >= {yearStartStr} AND Date <= {yearEndStr} ORDER BY Date";

            object[,] resultSet;
            string[] header;
            storeObject.Query(query, out header, out resultSet);

            if (resultSet != null && resultSet.GetLength(0) > 0)
            {
                count = resultSet.GetLength(0);
                scheduledDates = new string[count];

                for (int i = 0; i < count; i++)
                {
                    // Date comes back as DateTime, convert to string
                    scheduledDates[i] = FormatDateFromResult(resultSet[i, 0]);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Scheduler", $"Error getting scheduled days: {ex.Message}");
        }
    }

    /// <summary>
    /// Gets total work hours for a specific day.
    /// </summary>
    [ExportMethod]
    public void GetTotalHoursForDay(int day, int month, int year, out double totalHours)
    {
        totalHours = 0;

        try
        {

            DateTime dateAtMidnight = new DateTime(year, month, day);
            string dateTimeStr = FormatDateTimeForQuery(dateAtMidnight);
            var storeObject = (Store)store;

            string query = $@"SELECT StartTime, EndTime FROM ""{TABLE_NAME}"" WHERE Date = {dateTimeStr}";

            object[,] resultSet;
            string[] header;
            storeObject.Query(query, out header, out resultSet);

            if (resultSet != null && resultSet.GetLength(0) > 0)
            {
                for (int i = 0; i < resultSet.GetLength(0); i++)
                {
                    string startStr = resultSet[i, 0]?.ToString() ?? "";
                    string endStr = resultSet[i, 1]?.ToString() ?? "";

                    if (TimeSpan.TryParse(startStr, out TimeSpan start) &&
                        TimeSpan.TryParse(endStr, out TimeSpan end))
                    {
                        totalHours += (end - start).TotalHours;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Scheduler", $"Error calculating total hours: {ex.Message}");
        }
    }

    /// <summary>
    /// Copies time slots from one day to another day or range of days.
    /// </summary>
    [ExportMethod]
    public void CopyTimeSlots(int sourceDay, int sourceMonth, int sourceYear,
                               int targetStartDay, int targetStartMonth, int targetStartYear,
                               int targetEndDay, int targetEndMonth, int targetEndYear,
                               out bool success, out string message)
    {
        success = false;
        message = string.Empty;

        try
        {
            // Get source slots
            GetTimeSlotsForDay(sourceDay, sourceMonth, sourceYear,
                              out string[] startTimes, out string[] endTimes, out int slotCount);

            if (slotCount == 0)
            {
                message = "No time slots found on source day";
                return;
            }

            // Build time slots string
            string[] slots = new string[slotCount];
            for (int i = 0; i < slotCount; i++)
            {
                slots[i] = $"{startTimes[i]}-{endTimes[i]}";
            }
            string timeSlotsStr = string.Join(",", slots);

            // Save to target range
            DateTime targetStart = new DateTime(targetStartYear, targetStartMonth, targetStartDay);
            DateTime targetEnd = new DateTime(targetEndYear, targetEndMonth, targetEndDay);
            SaveTimeSlots(targetStart, targetEnd, timeSlotsStr, false, out success, out message);
        }
        catch (Exception ex)
        {
            message = $"Error copying time slots: {ex.Message}";
            Log.Error("Scheduler", message);
        }
    }

    #endregion
}
