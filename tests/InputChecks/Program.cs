using ProjectShockGL.UI;
using ProjectShockGL;
using ProjectShockGL.Core;
using System.Globalization;
using System.Reflection;

var count = 0;
void Check(bool ok) { if (!ok) throw new Exception($"Check {count+1} failed"); count++; }
var target = new Receiver();
InputInvoker.Invoke(target, "Number", "9", 2.5f); Check(target.Number == 2.5f);
InputInvoker.Invoke(target, "Number", "9"); Check(target.Number == 9);
InputInvoker.Invoke(target, "Flag", "true", 2.5f); Check(target.Flag);
InputInvoker.Invoke(target, "Ping", "unused", 2.5f); Check(target.Pings == 1);
InputInvoker.Invoke(target, "Pair", "3,4", 2.5f); Check(target.Sum == 7);
var culture = CultureInfo.CurrentCulture;
try {
 CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
 InputInvoker.Invoke(target, "Text", "fallback", 2.5f); Check(target.Text == "2.5");
} finally { CultureInfo.CurrentCulture = culture; }
InputInvoker.Invoke(target, "Number", "8", new object()); Check(target.Number == 8);
InputInvoker.Invoke(target, "Text", "fallback", null); Check(target.Text == null);
InputInvoker.Invoke(target, "Number", "6", null); Check(target.Number == 6);
InputInvoker.Invoke(target, "Double", "0", 2.5f); Check(target.Double == 2.5);
var game = new Game(); var world = new World();
typeof(Game).GetProperty("Instance")!.SetValue(null, game);
typeof(Game).GetProperty("World")!.SetValue(game, world);
try {
 var receiver = world.Spawn<Receiver>(); receiver.Name = "receiver";
 var timer = world.Spawn<ProjectShockGL.Placeables.TimerEvent>();
 timer.Outputs.Add(new OutputData { Event = "OnValueChanged", TargetName = "receiver", Input = "Number", Parameter = "99" });
 timer.Outputs.Add(new OutputData { Event = "OnFinished", TargetName = "receiver", Input = "Ping" });
 timer.Run(2); Check(receiver.Number == 2);
 TimerManager.Create().Update(.5f, .5f); Check(receiver.Number == 1.5f);
 TimerManager.Create().Update(2, 2); Check(receiver.Number == 0 && receiver.Pings == 1);
 timer.Run(3); world.Clear(); TimerManager.Create().Update(4, 4);
 Check(receiver.Number == 3);
} finally { world.Clear(); }
var inputType = typeof(ProjectShockGL.Input);
var hidden = BindingFlags.Static | BindingFlags.NonPublic;
var initializedField = inputType.GetField("_isInitialized", hidden)!;
var keys = (HashSet<Silk.NET.Input.Key>)inputType.GetProperty("CurrentKeys", hidden)!.GetValue(null)!;
var capture = inputType.GetProperty("ConsoleCapturesInput", hidden)!;
var suppress = inputType.GetProperty("SuppressGameplayThisFrame", hidden)!;
var wasInitialized = initializedField.GetValue(null);
try
{
 initializedField.SetValue(null, true);
 keys.Add(Silk.NET.Input.Key.W);
 Check(ProjectShockGL.Input.IsKey(Silk.NET.Input.Key.W));
 capture.SetValue(null, true);
 Check(ProjectShockGL.Input.GameplayBlocked && !ProjectShockGL.Input.IsKey(Silk.NET.Input.Key.W));
 Check(!ProjectShockGL.Input.IsKeyDown(Silk.NET.Input.Key.W));
 keys.Add(Silk.NET.Input.Key.GraveAccent);
 Check((bool)inputType.GetProperty("ConsoleTogglePressed", hidden)!.GetValue(null)!);
 capture.SetValue(null, false);
 suppress.SetValue(null, true);
 Check(!ProjectShockGL.Input.IsKey(Silk.NET.Input.Key.W));
 suppress.SetValue(null, false);
 Check(ProjectShockGL.Input.IsKey(Silk.NET.Input.Key.W));
}
finally
{
 keys.Clear();
 capture.SetValue(null, false);
 suppress.SetValue(null, false);
 initializedField.SetValue(null, wasInitialized);
}
Console.WriteLine("PASS: Console captures gameplay input but retains its toggle and suppresses the closing frame");
Check(ConsoleCommands.Execute("test.command 12 0.5 true Hello world without quotes"));
Check(CommandFixture.Number == 12 && CommandFixture.Amount == .5f && CommandFixture.Flag && CommandFixture.Text == "Hello world without quotes");
Check(!ConsoleCommands.Execute("test.command wrong 0.5 true text"));
Check(!ConsoleCommands.Execute("test.command 1 0.5 true"));
Check(!ConsoleCommands.Execute("test.ping extra"));
Check(!ConsoleCommands.Execute("unknown.command"));
Check(!ConsoleCommands.Execute("test.throw"));
Check(ConsoleCommands.Execute("help test.command"));
var lineType = typeof(UIManager).Assembly.GetType("ProjectShockGL.UI.ConsoleCommandLine")!;
var line = Activator.CreateInstance(lineType, true)!;
var instanceHidden = BindingFlags.Instance | BindingFlags.NonPublic;
void TypeLine(string value) { foreach (var c in value) lineType.GetMethod("Insert", instanceHidden)!.Invoke(line, [c]); }
void LineKey(Silk.NET.Input.Key key) => lineType.GetMethod("Key", instanceHidden)!.Invoke(line, [key]);
string LineValue() => (string)lineType.GetProperty("Value", instanceHidden)!.GetValue(line)!;
TypeLine("test.ping"); LineKey(Silk.NET.Input.Key.Enter);
Check(CommandFixture.Pings == 1 && LineValue() == "");
TypeLine("draft"); LineKey(Silk.NET.Input.Key.Up); Check(LineValue() == "test.ping");
LineKey(Silk.NET.Input.Key.Down); Check(LineValue() == "draft");
LineKey(Silk.NET.Input.Key.Left); LineKey(Silk.NET.Input.Key.Backspace); Check(LineValue() == "drat");
Console.WriteLine("PASS: Game assembly commands, typed arguments, unquoted strings, help, failures and command history");
Console.WriteLine($"PASS: {count} Input/Output checks");

public class Receiver : Entity
{
 public float Number; public bool Flag; public int Pings; public int Sum; public string? Text; public double Double;
 [Input("Number")] public void SetNumber(float value) => Number = value;
 [Input("Flag")] public void SetFlag(bool value) => Flag = value;
 [Input("Ping")] public void Ping() => Pings++;
 [Input("Pair")] public void Pair(int a, int b) => Sum = a+b;
 [Input("Text")] public void SetText(string? value) => Text = value;
 [Input("Double")] public void SetDouble(double value) => Double = value;
}

public static class CommandFixture
{
 public static int Number, Pings;
 public static float Amount;
 public static bool Flag;
 public static string Text = "";
 [ConsoleCommand("test.command", "Command in a separate game assembly")]
 public static void Set(int number, float amount, bool flag, string text) { Number=number; Amount=amount; Flag=flag; Text=text; }
 [ConsoleCommand("test.ping")] public static void Ping() => Pings++;
 [ConsoleCommand("test.throw")] public static void Fail() => throw new InvalidOperationException("Expected command failure");
}