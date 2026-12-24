using System;
using System.Globalization;
using Checked;

CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
Printed.Record = args.Length > 0 && args[0] == "--record";
if (Printed.Record) Console.OutputEncoding = new System.Text.UTF8Encoding(false);
else Printed.Only = args;
CollectionChecks.Run();
DataChecks.Run();
FlowChecks.Run();
GenericCallChecks.Run();
JsonChecks.Run();
LayoutChecks.Run();
NumberChecks.Run();
TaskEdgeChecks.Run();
TextFormatChecks.Run();
XmlChecks.Run();
return Printed.Finish();
