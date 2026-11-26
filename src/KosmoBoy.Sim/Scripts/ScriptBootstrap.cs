namespace KosmoBoy.Sim;

/// <summary>
/// Движковый код хоста скриптов — Python-модуль, исполняемый в отдельном скоупе интерпретатора.
/// Доверенный код: живёт вне скоупов программ и делает три вещи — бюджет инструкций
/// (sys.monitoring на 3.12+, трассировка опкодов и C-вызовов на 3.11), ограниченные builtins
/// с белым списком импорта и бридж «данные → данные»: картина и приказы пересекают границу
/// только JSON-строками, поэтому API программ — данные, и будущий вынос в отдельный процесс
/// меняет хост, а не программы (тикет 09).
/// </summary>
internal static class ScriptBootstrap
{
    public const string Source =
        """"
        # Движковый код хоста скриптов KosmoBoy (тикет 31). Доверенный: вне скоупов программ.
        import ast as _ast
        import builtins as _builtins
        import json as _json
        import math as _math
        import sys as _sys
        import traceback as _traceback

        API_VERSION = 2  # тикет 88: у ctx появились alarm/cancel_alarm/tick, у хостов — on_alarm/on_tick

        # Белый список импортов программ (тикет 09 § 6). Имена вне списков — обычный импорт,
        # которым доступны модули игрока из scripts/lib; запрещённое — ImportError всегда.
        ALLOWED_IMPORTS = frozenset({
            "math", "collections", "itertools", "dataclasses", "enum", "typing", "numpy",
        })
        FORBIDDEN_IMPORTS = frozenset({
            "time", "datetime", "os", "sys", "subprocess", "socket", "threading", "ctypes",
            "importlib", "builtins", "__builtin__", "gc", "signal", "platform", "locale",
            "code", "codeop", "compileall", "runpy", "site", "tempfile", "shutil", "pathlib",
            "io", "pickle", "shelve", "marshal", "pdb", "profile", "pstats", "timeit",
            "trace", "random",
        })

        C_CALL_COST = 1000  # фиксированная цена вызова C-функции (тикет 09 § 7)
        _BUDGET_MESSAGE = "превышен бюджет инструкций"


        class BudgetExceeded(Exception):
            pass


        # --- Бюджет инструкций ---

        _MONITORING = getattr(_sys, "monitoring", None)
        _TOOL_ID = 7


        def _run_with_budget(fn, budget):
            """Исполнить fn() под бюджетом; вернуть (результат, израсходованные инструкции)."""
            used = {"value": 0}
            if _MONITORING is not None:
                # Python 3.12+: детальный счёт PEP 669.
                events = _MONITORING.events
                charge = {events.INSTRUCTION: 1}
                c_call = getattr(events, "C_CALL", None)
                if c_call is not None:
                    charge[c_call] = C_CALL_COST
                tracked = sum(charge)

                def on_event(code, instruction_count, event, arg):
                    used["value"] += charge.get(event, 0)
                    if used["value"] > budget:
                        raise BudgetExceeded(_BUDGET_MESSAGE)

                _MONITORING.use_tool_id(_TOOL_ID, "kosmoboy")
                _MONITORING.set_events(_TOOL_ID, tracked)
                _MONITORING.register_callback(_TOOL_ID, on_event)
                try:
                    return fn(), used["value"]
                finally:
                    _MONITORING.set_events(_TOOL_ID, 0)
                    _MONITORING.register_callback(_TOOL_ID, None)
                    _MONITORING.free_tool_id(_TOOL_ID)

            # Фолбэк 3.11: опкоды через settrace, C-вызовы через setprofile.
            def tracer(frame, event, arg):
                if event == "call":
                    frame.f_trace_opcodes = True
                    return tracer
                if event == "opcode":
                    used["value"] += 1
                    if used["value"] > budget:
                        raise BudgetExceeded(_BUDGET_MESSAGE)
                return tracer

            def profiler(frame, event, arg):
                if event == "c_call":
                    used["value"] += C_CALL_COST
                    if used["value"] > budget:
                        raise BudgetExceeded(_BUDGET_MESSAGE)
                return profiler

            old_trace, old_profile = _sys.gettrace(), _sys.getprofile()
            _sys.settrace(tracer)
            _sys.setprofile(profiler)
            try:
                return fn(), used["value"]
            finally:
                _sys.settrace(old_trace)
                _sys.setprofile(old_profile)


        def call_hook(hook, ctx, budget, extra_json=None):
            """Вызвать хук под бюджетом; исключения не роняют прогон. Ответ — JSON-строка:
            status ok|budget|error, used, traceback. extra_json — JSON-список позиционных
            аргументов после ctx (тикет 88: on_alarm получает имя будильника, on_tick — dt)."""
            try:
                extra = _json.loads(extra_json) if extra_json else ()
                _, used = _run_with_budget(lambda: hook(ctx, *extra), budget)
                return _json.dumps({"status": "ok", "used": used})
            except BudgetExceeded:
                return _json.dumps({"status": "budget", "used": budget})
            except BaseException:
                return _json.dumps(
                    {"status": "error", "traceback": _traceback.format_exc()},
                    ensure_ascii=False,
                )


        # --- Песочница: ограниченные builtins и импорт ---

        _DENIED_BUILTINS = frozenset({
            "open", "exec", "eval", "compile", "input", "breakpoint", "help", "exit", "quit",
        })


        def _guarded_import(name, globals=None, locals=None, fromlist=(), level=0):
            root = name.split(".")[0] if name else ""
            if root in FORBIDDEN_IMPORTS:
                raise ImportError(f"Импорт «{root}» запрещён песочницей скриптов")
            return _builtins.__import__(name, globals, locals, fromlist, level)


        def make_safe_builtins():
            """Все встроенные имена, кроме опасных; __import__ заменён на белый список.
            Песочница — граница детерминизма и устойчивости, не безопасности (ADR 0002).
            __build_class__ возвращён явно: без него не исполняется оператор class,
            а dataclasses/enum/typing из белого списка бессмысленны без своих классов."""
            safe = {}
            for name in dir(_builtins):
                if name in _DENIED_BUILTINS:
                    continue
                if name.startswith("_") and name != "__build_class__":
                    continue
                safe[name] = getattr(_builtins, name)
            safe["__import__"] = _guarded_import
            return safe


        def add_library_path(directory):
            """Добавить каталог библиотек программ (scripts/lib) в sys.path — путь даёт
            клиент, ядро C# файловую систему не читает (тикет 88). Первый в пути: библиотека
            игры не перекрывается случайными одноимёнными модулями из site-packages."""
            if directory and directory not in _sys.path:
                _sys.path.insert(0, directory)


        def load_program(code, filename):
            """Скомпилировать программу и исполнить в собственном пространстве имён.
            Синтаксическая ошибка и запрещённый импорт отклоняются при запуске (T16).
            Возвращает dict глобалов программы."""
            tree = _ast.parse(code, filename)
            forbidden = scan_imports(tree)
            if forbidden:
                raise ImportError(
                    f"Запрещённый импорт отклонён при запуске: {', '.join(sorted(forbidden))}"
                )
            module_globals = {
                "__builtins__": make_safe_builtins(),
                "__name__": filename,
                "__file__": filename,
            }
            exec(compile(tree, filename, "exec"), module_globals)
            if not (callable(module_globals.get("on_start")) or callable(module_globals.get("on_event"))):
                raise ImportError("В программе нет ни on_start, ни on_event: программа не запускается")
            return module_globals


        def scan_imports(tree):
            """Корни импортов из дерева AST, попадающие в запретный список."""
            forbidden = set()
            for node in _ast.walk(tree):
                if isinstance(node, _ast.Import):
                    for alias in node.names:
                        root = alias.name.split(".")[0]
                        if root in FORBIDDEN_IMPORTS:
                            forbidden.add(root)
                elif isinstance(node, _ast.ImportFrom) and node.level == 0 and node.module:
                    root = node.module.split(".")[0]
                    if root in FORBIDDEN_IMPORTS:
                        forbidden.add(root)
            return forbidden


        def scan_global_writes(code, filename):
            """Имена, перезаписываемые хуками через global: их значения — состояние
            вне ctx.state, о чём предупреждают при запуске (тикет 09 § 2)."""
            tree = _ast.parse(code, filename)
            names = set()
            for node in _ast.walk(tree):
                if isinstance(node, _ast.Global):
                    names.update(node.names)
            return sorted(names)


        def bindings_snapshot(module_globals):
            """Снимок имён верхнего уровня для проверки «хук изменил имя»."""
            return _json.dumps(
                {key: id(value) for key, value in module_globals.items() if not key.startswith("__")})


        def changed_bindings(module_globals, snapshot_json):
            """Имена верхнего уровня, перепривязанные или удалённые после снимка."""
            snapshot = _json.loads(snapshot_json)
            changed = sorted(
                key
                for key, value in module_globals.items()
                if not key.startswith("__") and (key not in snapshot or snapshot[key] != id(value))
            )
            removed = sorted(key for key in snapshot if key not in module_globals)
            return {"changed": changed, "removed": removed}


        # --- ctx и приказы ---

        class OrderSink:
            """Приказы — данные (тикет 09 § 5): методы копят описания, движок переводит
            их в Submit общего командного слоя. Неизвестный вид движок отклонит."""

            def __init__(self, sink):
                self._sink = sink

            def _push(self, kind, at, args):
                entry = {"kind": kind}
                if at is not None:
                    entry["at"] = at
                if args:
                    entry["args"] = args
                self._sink.append(entry)

            def burn(self, delta_v_m_s=None, preset=None, direction_rad=None, throttle=None, at=None):
                if delta_v_m_s is None:
                    raise TypeError("burn требует delta_v_m_s")
                args = {"delta_v_m_s": delta_v_m_s}
                if preset is not None:
                    args["preset"] = preset
                if direction_rad is not None:
                    args["direction_rad"] = direction_rad
                if throttle is not None:
                    args["throttle"] = throttle
                self._push("burn", at, args)

            def attitude(self, preset=None, direction_rad=None, at=None):
                args = {}
                if preset is not None:
                    args["preset"] = preset
                if direction_rad is not None:
                    args["direction_rad"] = direction_rad
                self._push("attitude", at, args)

            def sensors(self, radar=None, at=None):
                if radar is None:
                    raise TypeError("sensors требует radar: active или silent")
                self._push("sensors", at, {"radar": radar})

            def ecm(self, mode=None, at=None):
                if mode is None:
                    raise TypeError("ecm требует mode: noise, deceive или off")
                self._push("ecm", at, {"mode": mode})

            def decoys(self, at=None):
                self._push("decoys", at, None)

            def jettison(self, tank=None, at=None):
                if tank is None:
                    raise TypeError("jettison требует tank: индекс бака")
                self._push("jettison", at, {"tank": tank})

            def tank_order(self, tanks=None, at=None):
                if tanks is None:
                    raise TypeError("tank_order требует tanks: порядок индексов баков")
                self._push("tank_order", at, {"tanks": list(tanks)})


        class ScriptContext:
            """ctx — единственный вход программы в мир (тикет 09). Данные только своей
            стороны: картина строится из Observation, истинных положений чужих объектов нет."""

            __slots__ = ("api_version", "state", "_picture", "_event", "_orders", "_log")

            def __init__(self, picture, state):
                self.api_version = API_VERSION
                self.state = state
                self._picture = picture
                self._event = None
                self._orders = []
                self._log = []

            @property
            def now(self):
                return self._picture["now"]

            @property
            def ship(self):
                return self._picture["ship"]

            @property
            def bodies(self):
                return self._picture["bodies"]

            @property
            def tracks(self):
                sensors = self._picture["sensors"]
                return sensors["tracks"] if sensors else []

            @property
            def sensors(self):
                return self._picture["sensors"]

            @property
            def nav(self):
                return self._picture["nav"]

            @property
            def event(self):
                return self._event

            @property
            def orders(self):
                return OrderSink(self._orders)

            def log(self, message):
                self._log.append(str(message))

            # Будильники и тик (тикет 88): копятся в той же очереди _orders, что и приказы, —
            # заявки идут через ctx тем же путём. Отказ «в прошлом» — не ошибка программы:
            # хост отклонит заявку с записью в журнал, программа продолжит работать.

            def alarm(self, t, name):
                """Поставить будильник на момент t игрового времени; повторное имя заменяет."""
                if isinstance(t, bool) or not isinstance(t, (int, float)) or not _math.isfinite(t):
                    raise TypeError("alarm требует t: конечное число игрового времени, с")
                if not isinstance(name, str) or not name:
                    raise TypeError("alarm требует name: непустая строка")
                self._orders.append({"kind": "alarm", "at": t, "args": {"name": name}})

            def cancel_alarm(self, name):
                """Снять ещё не сработавший будильник; неизвестное имя хост отклонит."""
                if not isinstance(name, str) or not name:
                    raise TypeError("cancel_alarm требует name: непустая строка")
                self._orders.append({"kind": "cancel_alarm", "args": {"name": name}})

            def tick(self, period=None):
                """Заявить тики on_tick(ctx, dt) с периодом period, с; без аргумента — отменить.
                Хост клампит период снизу 0,25 с; шаг тики не дробят, на ускорении редеют."""
                if period is not None:
                    if isinstance(period, bool) or not isinstance(period, (int, float)) \
                            or not _math.isfinite(period) or period <= 0:
                        raise TypeError("tick требует period: конечное положительное число секунд")
                    self._orders.append({"kind": "tick", "args": {"period": period}})
                else:
                    self._orders.append({"kind": "tick", "args": {}})


        # --- Бридж: всё через JSON-строки, чтобы API оставался данными ---

        def build_ctx(picture_json):
            return ScriptContext(_json.loads(picture_json), {})


        def set_picture(ctx, picture_json):
            ctx._picture = _json.loads(picture_json)
            ctx._event = None
            ctx._orders = []
            ctx._log = []


        def set_event(ctx, event_json):
            ctx._event = _json.loads(event_json)


        def drain_to_json(ctx):
            return _json.dumps({"orders": ctx._orders, "log": ctx._log}, ensure_ascii=False)


        _DROPPED = object()
        _JSON_LIMIT = 2 ** 53


        def _convert_jsonable(value, path, dropped):
            if value is None or isinstance(value, bool):
                return value
            if isinstance(value, int):
                if -_JSON_LIMIT <= value <= _JSON_LIMIT:
                    return value
                dropped.append(path)
                return _DROPPED
            if isinstance(value, float):
                if _math.isfinite(value):
                    return value
                dropped.append(path)
                return _DROPPED
            if isinstance(value, str):
                return value
            if isinstance(value, (list, tuple)):
                result = []
                for index, item in enumerate(value):
                    converted = _convert_jsonable(item, f"{path}/{index}", dropped)
                    if converted is not _DROPPED:
                        result.append(converted)
                return result
            if isinstance(value, dict):
                result = {}
                for key, item in value.items():
                    converted = _convert_jsonable(item, f"{path}/{key}", dropped)
                    if converted is not _DROPPED:
                        result[str(key)] = converted
                return result
            dropped.append(path)
            return _DROPPED


        def state_to_json(state):
            """Снять ctx.state: движок владеет состоянием между вызовами хуков.
            Несовместимые с JSON значения дают предупреждение и не сохраняются (тикет 09 § 9)."""
            dropped = []
            converted = _convert_jsonable(dict(state), "", dropped)
            if converted is _DROPPED:
                converted = {}
            return _json.dumps({"state": converted, "dropped": dropped}, ensure_ascii=False)


        def state_from_json(state, snapshot_json):
            """Залить состояние обратно в dict программы: значения вне JSON до следующего
            вызова хука не доживают — поведение совпадает с сохранением и загрузкой."""
            data = _json.loads(snapshot_json)
            state.clear()
            state.update(data)


        def format_active_error():
            """Трассировка активной ошибки загрузки (вызывается внутри except)."""
            return _traceback.format_exc()
        """";
}
