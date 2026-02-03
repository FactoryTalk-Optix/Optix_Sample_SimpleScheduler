#region Using directives
using System;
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

public class SchedulerSetup : BaseNetLogic
{
    private IUANode store;
    private const string TABLE_NAME = "SchedulerTimeSlots";

    [ExportMethod]
    public void InitializeStore()
    {
        store = LogicObject.GetAlias("SchedulerStore");
        if (store == null)
        {
            Log.Warning("Scheduler", "SchedulerStore alias not configured. Database operations will fail.");
            return;
        }

        EnsureTableExists();
    }

    /// <summary>
    /// Creates the SchedulerTimeSlots table if it doesn't exist.
    /// Table structure: Id, Date, StartTime, EndTime
    /// </summary>
    private void EnsureTableExists()
    {
        try
        {
            var storeObject = (Store)store;
            var tableNode = storeObject.Tables.Get<Table>(TABLE_NAME);
            
            if (tableNode == null)
            {
                // Table doesn't exist, create it using FTOptix API
                var newTable = InformationModel.Make<Table>(TABLE_NAME);
                
                // Add columns using FTOptix Column API
                // Date stored as DateTime (at midnight of that day)
                var dateColumn = InformationModel.Make<StoreColumn>("Date");
                dateColumn.DataType = OpcUa.DataTypes.DateTime;
                newTable.Columns.Add(dateColumn);
                
                var startTimeColumn = InformationModel.Make<StoreColumn>("StartTime");
                startTimeColumn.DataType = OpcUa.DataTypes.String;
                newTable.Columns.Add(startTimeColumn);
                
                var endTimeColumn = InformationModel.Make<StoreColumn>("EndTime");
                endTimeColumn.DataType = OpcUa.DataTypes.String;
                newTable.Columns.Add(endTimeColumn);
                
                storeObject.Tables.Add(newTable);
                
                Log.Info("Scheduler", "SchedulerTimeSlots table created successfully.");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Scheduler", $"Error creating table: {ex.Message}");
        }
    }
}
