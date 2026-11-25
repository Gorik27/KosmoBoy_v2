using KosmoBoy.Cli;
using KosmoBoy.Sim;

// Консоль — официальный headless-способ прогона: сценарий на входе, отчёт на выходе.
// Отчёт печатается в UTF-8 при любом коде страницы консоли, чтобы кириллица не зависела от машины.
var encoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
using var output = new StreamWriter(Console.OpenStandardOutput(), encoding) { AutoFlush = true };
using var error = new StreamWriter(Console.OpenStandardError(), encoding) { AutoFlush = true };

var exitCode = CliRunner.Execute(args, output, error);

// Интерпретатор Python (тикет 31) надо корректно остановить до конца процесса: без этого
// завершение зависает на потоках pythonnet. В тестах CliRunner вызывается напрямую,
// без Main, — там интерпретатор живёт до конца процесса и гасится им же.
if (ScriptRuntime.Available)
{
    ScriptRuntime.Shutdown();
}

return exitCode;
