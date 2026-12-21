using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

public sealed class MsiDatabase : IDisposable
{
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiOpenDatabase(string path, IntPtr mode, out uint database);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiDatabaseOpenView(uint database, string query, out uint view);
    [DllImport("msi.dll")] private static extern uint MsiViewExecute(uint view, uint record);
    [DllImport("msi.dll")] private static extern uint MsiViewModify(uint view, int mode, uint record);
    [DllImport("msi.dll")] private static extern uint MsiCreateRecord(uint fields);
    [DllImport("msi.dll")] private static extern uint MsiRecordSetInteger(uint record, uint field, int value);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiRecordSetString(uint record, uint field, string value);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiRecordSetStream(uint record, uint field, string file);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiGetSummaryInformation(uint database, string path, uint updates, out uint summary);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiSummaryInfoSetProperty(uint summary, uint property, uint type, int value, IntPtr time, string text);
    [DllImport("msi.dll")] private static extern uint MsiSummaryInfoPersist(uint summary);
    [DllImport("msi.dll")] private static extern uint MsiDatabaseCommit(uint database);
    [DllImport("msi.dll")] private static extern uint MsiCloseHandle(uint handle);

    private readonly uint database;
    public MsiDatabase(string path)
    {
        Check(MsiOpenDatabase(path, new IntPtr(3), out database), "create MSI");
    }

    public void Execute(string sql, object[] values)
    {
        uint view;
        Check(MsiDatabaseOpenView(database, sql, out view), sql);
        uint record = 0;
        try
        {
            if (values != null)
            {
                record = MsiCreateRecord((uint)values.Length);
                if (record == 0) throw new InvalidOperationException("MSI record allocation failed.");
                for (uint index = 1; index <= values.Length; index++)
                {
                    object value = values[index - 1];
                    if (value == null) continue;
                    if (value is int) Check(MsiRecordSetInteger(record, index, (int)value), sql);
                    else Check(MsiRecordSetString(record, index, Convert.ToString(value)), sql);
                }
            }
            Check(MsiViewExecute(view, record), sql);
        }
        finally
        {
            if (record != 0) MsiCloseHandle(record);
            MsiCloseHandle(view);
        }
    }

    public void SetSummary(System.Collections.IDictionary metadata)
    {
        uint summary;
        Check(MsiGetSummaryInformation(database, null, (uint)metadata.Count, out summary), "open MSI summary");
        try
        {
            foreach (System.Collections.DictionaryEntry entry in metadata)
            {
                uint id = Convert.ToUInt32(entry.Key);
                if (entry.Value is int)
                    Check(MsiSummaryInfoSetProperty(summary, id, 3, (int)entry.Value, IntPtr.Zero, null), "write MSI integer summary");
                else
                    Check(MsiSummaryInfoSetProperty(summary, id, 30, 0, IntPtr.Zero, (string)entry.Value), "write MSI text summary");
            }
            Check(MsiSummaryInfoPersist(summary), "save MSI summary");
        }
        finally { MsiCloseHandle(summary); }
    }

    public void AddBinary(string name, string path) =>
        AddBinaryRow("SELECT `Name`, `Data` FROM `Binary`", name, path);

    public void AddStream(string name, string path) =>
        AddBinaryRow("SELECT `Name`, `Data` FROM `_Streams`", name, path);

    private void AddBinaryRow(string query, string name, string path)
    {
        uint view;
        Check(MsiDatabaseOpenView(database, query, out view), "open MSI binary table");
        uint record = MsiCreateRecord(2);
        try
        {
            Check(MsiViewExecute(view, 0), "initialize MSI stream view");
            Check(MsiRecordSetString(record, 1, name), "name MSI stream");
            Check(MsiRecordSetStream(record, 2, path), "load MSI stream");
            Check(MsiViewModify(view, 1, record), "insert MSI stream");
        }
        finally { MsiCloseHandle(record); MsiCloseHandle(view); }
    }

    public void Commit() { Check(MsiDatabaseCommit(database), "commit MSI"); }
    public void Dispose() { MsiCloseHandle(database); }

    private static void Check(uint code, string operation)
    {
        if (code != 0) throw new Win32Exception((int)code, operation + " failed (MSI " + code + ").");
    }
}
