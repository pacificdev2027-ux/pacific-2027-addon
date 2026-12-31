using System.Collections.Generic;

namespace Pacific2027.WarRoom;

internal enum RowKind { Group, Flight, Squadron, Wing, Base }

/// <summary>One line of a war room table: a picture, a name, what it is doing, its state at the right. <see cref="Id"/> or <see cref="BaseId"/> says what a click goes to.</summary>
internal sealed class TableRow
{
    public RowKind Kind; public int Id; public string BaseId;
    public string Name, Line, Right, Alert, Unit;
    public bool Low;
}

/// <summary>A heading and the lines under it.</summary>
internal sealed class TablePart
{
    public string Head; public List<TableRow> Rows;
}
