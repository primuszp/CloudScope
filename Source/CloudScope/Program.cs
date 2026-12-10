using CloudScope;

Console.WriteLine("CloudScope viewer");
Console.WriteLine();
Console.WriteLine("Camera controls:");
Console.WriteLine("  Left drag      - Orbit");
Console.WriteLine("  Right drag     - Pan  (clicked point stays under cursor)");
Console.WriteLine("  Scroll         - Zoom (depth-aware)");
Console.WriteLine("  W/A/S/D/Q/E    - FPS navigation");
Console.WriteLine("  Escape         - Exit");
Console.WriteLine();
Console.WriteLine("Command line:");
Console.WriteLine("  OPEN <path> [max-points]    - Load an uncompressed LAS point cloud");
Console.WriteLine("  OPENPLY <path> [max-points] - Load ASCII or binary PLY vertices");
Console.WriteLine("  OPENXYZ <path> [max-points] - Load XYZ text points");
Console.WriteLine("  OPENPTS <path> [max-points] - Load PTS text points");
Console.WriteLine("  INDEX <path> [dir] [Source] - Index a cloud of any size; Source keeps LAS record numbers");
Console.WriteLine("  OPENSTORE <store dir>       - Stream an indexed cloud straight off disk");
Console.WriteLine("  SCRIPT <path>               - Run a file of commands, one per line");
Console.WriteLine("  SETVAR ? *                  - List the system variables");
Console.WriteLine("  Enter / Space               - Submit or repeat the last command");
Console.WriteLine("  Up / Down                   - Browse command history");
Console.WriteLine("  Tab                         - Complete keywords and command names");
Console.WriteLine("  Escape                      - Cancel the active command");
Console.WriteLine("  \u0027COMMAND                    - Run a transparent command inside another");
Console.WriteLine("  F1 / F2                     - Help / expanded command history");
Console.WriteLine("  HELP / HELP <command>       - List every command, or explain one");
Console.WriteLine();

using var viewer = ViewerHostFactory.Create(1600, 900);
viewer.Run();

return 0;
