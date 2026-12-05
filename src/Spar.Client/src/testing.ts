// The engine of @spar/app/testing (plan section 5, level 3): a fake host for page tests. It speaks the real bridge
// protocol to the page's own connection, so every scripted value crosses the generated encoders and decoders exactly as
// a real host's would: a bigint, bytes, an enum member, a null. The generated testing module passes it the app's
// commands with their wire functions; app code imports only `fakeSpar` from there.
import { fakeBlob, fakeBlobs, type SparBlob } from "./blobs.js";
import type { BridgeChannel } from "./connection.js";
import { decode, encode, protocolVersion, type BridgeMessage } from "./protocol.js";
import { resetConfiguration, type Call, type CallError, type ErrorCases, type Result } from "./results.js";
import { setColorScheme } from "./colorScheme.js";
import type { FileAccess, PickedFile } from "./files.js";
import { contentsOf, dropOn, fakeFile, fileCommands, fileStore, openedIn, type FakeOpening } from "./testingFiles.js";
import { shell } from "./shell.js";
import { connectSpar } from "./sdk.js";
import { windows, type CloseRequest, type GuardsOutcome } from "./windows.js";
import { zoom } from "./zoom.js";
import type { SystemEventName } from "./system.js";
import { taskbarCallsOf, taskbarCodecs, type FakeTaskbarCalls } from "./testingTaskbar.js";
import { notificationCodecs } from "./testingNotifications.js";
import { find } from "./find.js";
import { capture } from "./capture.js";
import { menus } from "./menus.js";
import { dialogs } from "./dialogs.js";
import { fakeMenus, showMenuCodec, shownMenus, type FakeMenu } from "./testingMenus.js";

export type { FakeMenu, FakeMenuItem } from "./testingMenus.js";
export type { FakeTaskbarCalls } from "./testingTaskbar.js";
export type { FakeOpening } from "./testingFiles.js";

/** @internal One command as the generated testing module describes it: its names and its wire functions. */
export interface CommandCodec {
  readonly contract: string;
  readonly command: string;
  /** Reads the request from its JSON; absent for a command without a request. */
  readonly request?: ((json: string) => unknown) | undefined;
  /** Writes the result's JSON; absent for a command without a value. */
  readonly value?: ((value: unknown) => string) | undefined;
  /** Whether the command is a stream or a subscription, whose `value` writes one item. */
  readonly stream?: "stream" | "subscription" | undefined;
  /** Writes a declared error's JSON, its code included; absent when the command declares none. */
  readonly error?: ((code: string, payload: unknown) => string) | undefined;
}

/** A generated command function, such as `pages.get`; streams and subscriptions are scripted with `stream`. */
export type Command = (...args: never[]) => PromiseLike<unknown>;

/** The request a command takes, or `undefined` for one without a request. */
export type RequestOf<F> = F extends (...args: infer A) => unknown ? (A extends [infer R, ...unknown[]] ? R : undefined) : never;

/** The value a command's call succeeds with. */
export type ValueOf<F> = F extends (...args: never[]) => Call<infer T, infer _E> ? T : never;

/** The declared errors of a command's call: case name to payload. */
export type ErrorsOf<F> = F extends (...args: never[]) => Call<infer _T, infer E> ? E : never;

/** The arguments `succeed` takes: none for a command without a value. */
export type ValueArgs<T> = [T] extends [void] ? [] : [value: T];

/** The arguments after the case name: none for a case without a payload. */
export type PayloadArgs<P> = [P] extends [undefined] ? [] : [payload: P];

/** An infrastructure failure to script: the fields a host sends. The SDK adds the call's names itself. */
export type ScriptedFailure = Pick<CallError, "kind" | "code" | "execution">;

/** A generated stream or subscription function, such as `pages.changes`. */
export type StreamCommand = (...args: never[]) => AsyncIterable<unknown>;

/** The values a stream or subscription carries. */
export type ItemOf<F> = F extends (...args: never[]) => AsyncIterable<Result<infer T, infer _E, infer _V>> ? T : never;

/** The declared errors that can end a stream or subscription. */
export type StreamErrorsOf<F> = F extends (...args: never[]) => AsyncIterable<Result<infer _T, infer E, infer _V>> ? E : never;

/**
 * What a page test does with the streams and subscriptions the page opens of one command. Values pushed before the page
 * opens one wait for it; afterwards they go to every one that is open. A stream nobody scripted stays open with nothing,
 * as a subscription with no change does.
 */
export interface StreamScript<R, T, E extends ErrorCases> {
  /** Sends values, in order, as one batch. */
  push(...values: T[]): void;
  /** Tells a subscription the backend dropped `dropped` values for a page that fell behind: the page sees a gap. */
  gap(dropped: number): void;
  /** Ends the open ones: a stream finished, or a subscription whose backend stopped it. */
  end(): void;
  /** Ends the open ones with a declared error, their last item. */
  fail<K extends keyof E & string>(code: K, ...payload: PayloadArgs<E[K]>): void;
  /** Ends the open ones with an infrastructure failure, as a host would report it. */
  failWith(error: ScriptedFailure): void;
  /** The requests of the ones the page opened, in order. */
  readonly opened: readonly R[];
}

declare const replyBrand: unique symbol;

/** What a scripted answer does with one call; made only by the `reply` an `answer` handler receives. */
export interface Reply {
  readonly [replyBrand]: true;
}

/** The replies an `answer` handler can give, typed by its command. */
export interface Replies<T, E extends ErrorCases> {
  succeed(...value: ValueArgs<T>): Reply;
  fail<K extends keyof E & string>(code: K, ...payload: PayloadArgs<E[K]>): Reply;
  failWith(error: ScriptedFailure): Reply;
  hang(): Reply;
}

/**
 * How the fake backend answers one command, from now on, for every call until scripted again. Each method replaces the
 * last one's behaviour.
 */
export interface Script<R, T, E extends ErrorCases> {
  /** Every call succeeds with this value. */
  succeed(...value: ValueArgs<T>): void;
  /** Every call ends with this declared error. */
  fail<K extends keyof E & string>(code: K, ...payload: PayloadArgs<E[K]>): void;
  /** Every call ends with this infrastructure failure, as a host would report it. */
  failWith(error: ScriptedFailure): void;
  /** Calls never answer. Aborting one cancels it, and the backend confirms: `cancelled` / `stopped`. */
  hang(): void;
  /** Each call is answered by `handler`, from its request; it may wait, to test what the page shows meanwhile. */
  answer(handler: (request: R, reply: Replies<T, E>) => Reply | Promise<Reply>): void;
}

/**
 * A fake backend for page tests, connected in place of the host: the generated contract modules call it as they would
 * call a real one. A command nobody scripted is refused (`rejected` / `unknown-command`), with a console error naming it.
 */
export interface FakeSpar {
  /**
   * Scripts one command, such as `spar.on(pages.get)`. The SDK's own `setColorScheme` is a command too: it succeeds
   * until a test scripts it otherwise, such as `spar.on(setColorScheme).fail("notSaved")`.
   */
  on<F extends Command>(command: F): Script<RequestOf<F>, ValueOf<F>, ErrorsOf<F>>;
  /** The requests the page sent to one command, in order, read back from the wire: `spar.calls(setColorScheme)` gives the schemes. */
  calls<F extends Command>(command: F): readonly RequestOf<F>[];
  /**
   * Scripts the streams or subscriptions the page opens of one command, such as `spar.stream(pages.changes)`: push
   * values, report a gap, end them. Cancelling one, as leaving its loop does, is confirmed: `cancelled` / `stopped`.
   */
  stream<F extends StreamCommand>(command: F): StreamScript<RequestOf<F>, ItemOf<F>, StreamErrorsOf<F>>;
  /**
   * Asks the page's close guards (`windows.onCloseRequested`) as the host does when its window is asked to close, and
   * resolves with their answer: `"close"`, `"keep"`, `{ ask }`, or `"failed"` when a guard threw. A user's close that
   * is not automated unless the request says otherwise; aborting `signal` ends the request without the guards, as a
   * session-end deadline does, and rejects with the signal's reason.
   */
  requestClose(request?: FakeCloseRequest): Promise<GuardsOutcome>;
  /**
   * The values the page gave `windows.closeWith`, in order (`null` for none), read back from the wire. A page test of a
   * modal asserts its result with it; `windows.showModal` gives `dismissed` until a test scripts it, such as
   * `spar.on(windows.showModal).succeed({ changed: true })`.
   */
  closedWith(): readonly unknown[];
  /**
   * Sends `backend-updated` as a Debug host does after Hot Reload applied a C# edit: the page's `onBackendUpdate`
   * handlers run, then the development overlay's toast shows unless `configureSpar({ backendUpdateToast: false })`.
   * Revisions count from 1 for each fake; `types` are the updated types' full names. Delivered asynchronously, as a
   * host message is: await a microtask (or the page's reaction) before asserting.
   */
  backendUpdate(update?: FakeBackendUpdate): void;
  /**
   * The window's zoom changes to `factor`, as Ctrl+wheel would: `zoom.get()` and the `zoom.onChange` handlers see it
   * once delivered (await a microtask). `zoom.set(factor)` succeeds and does the same, until a test scripts it.
   */
  zoom(factor: number): void;
  /**
   * The machine sends a power or session event, as the host does: the page's `system.on(name)` handlers run once it is
   * delivered (await a microtask).
   */
  systemEvent(name: SystemEventName): void;
  /**
   * Whether the page's window can show the taskbar's progress and badge, as the host says when the page opens:
   * `taskbar.isAvailable` reads it once delivered (await a microtask). False until a test says otherwise.
   */
  taskbarAvailable(available: boolean): void;
  /** What the page asked of its taskbar, read back from the wire (`spar.calls` takes only calls that answer). */
  taskbarCalls(): FakeTaskbarCalls;
  /**
   * A blob for a scripted reply, such as `spar.on(reports.export).succeed(spar.blob(bytes, "text/csv", "report.csv"))`:
   * the page reads its bytes from the fake, and its `url` is the address a real handle would have, which nothing serves
   * in a page test.
   */
  blob(bytes: Uint8Array, contentType: string, name?: string): SparBlob;
  /**
   * A file for a scripted dialog or a drop, such as `spar.on(files.open).succeed(spar.file("notes.md", "# Notes"))`:
   * the fake keeps its contents, so the page's `readText()` reads them and its `writeText()` replaces them.
   */
  file(name: string, contents?: string | Uint8Array, access?: FileAccess): PickedFile;
  /** What the fake holds for a file now: the test's contents, or what the page wrote since. */
  contents(file: PickedFile): Uint8Array | undefined;
  /**
   * Drops files on an element as a person would, from the OS: the page's drop area (`files.dropTarget`) gets the drag
   * events, and its claim of the drop is answered with these files.
   */
  drop(area: Element, dropped: readonly PickedFile[]): void;
  /**
   * Chooses the item with this label in the next menu the page shows (`menus.show`), in a submenu too, as a click on it
   * would; the page then runs it. Menus close with nothing chosen, `dismissed`, unless a test arms a choice; an armed
   * label the menu has no enabled item for dismisses it, with a console error.
   */
  chooseMenuItem(label: string): void;
  /** The menus the page showed, in order, with their points and their items as the user sees them. */
  menus(): readonly FakeMenu[];
  /**
   * The grants the page opened outside the app, in order: `file` for `openWithDefaultApp()`, `reveal` for `reveal()`,
   * each by its name. Both succeed in a page test; links are commands, read with `spar.calls(shell.openExternal)` and
   * scripted with `spar.on(shell.openExternal)`.
   */
  opened(): readonly FakeOpening[];
  /**
   * The C# actions the page ran (`backendActions` from `@spar/app/actions`, by a menu or a shortcut), by id, in order.
   * Each succeeds in a page test: the C# side runs in window tests.
   */
  ranActions(): readonly string[];
}

/** A backend update a page test sends: the updated types' full names, none by default. */
export interface FakeBackendUpdate {
  readonly types?: readonly string[];
}

/** A close request a page test sends: by default a user's, not automated. */
export interface FakeCloseRequest {
  readonly reason?: CloseRequest["reason"];
  readonly automated?: boolean;
  readonly signal?: AbortSignal;
}

type Answer =
  | { readonly kind: "value"; readonly value: unknown }
  | { readonly kind: "error"; readonly code: string; readonly payload: unknown }
  | { readonly kind: "failure"; readonly error: ScriptedFailure }
  | { readonly kind: "hang" };

type Behaviour = (request: unknown) => Answer | Promise<Answer>;

const replies: Replies<unknown, Record<string, unknown>> = {
  succeed: (...value: unknown[]) => reply({ kind: "value", value: value[0] }),
  fail: (code: string, ...payload: unknown[]) => reply({ kind: "error", code, payload: payload[0] }),
  failWith: error => reply({ kind: "failure", error }),
  hang: () => reply({ kind: "hang" }),
};

/**
 * @internal Called by the generated `fakeSpar`: resets the failure hooks and connects the page's SDK to a new fake host.
 * `commands` maps each generated command function to its names and wire functions.
 */
export function createFakeSpar(appCommands: ReadonlyMap<unknown, CommandCodec>, fingerprint: string): FakeSpar {
  resetConfiguration();
  fakeBlobs.clear();
  const commands = new Map(appCommands);
  commands.set(setColorScheme, colorSchemeCodec);
  for (const [dialog, codec] of fileCommands()) {
    commands.set(dialog, codec);
  }

  const { store, codecs: fileCodecs } = fileStore();
  for (const [codec] of fileCodecs) {
    commands.set(codec, codec);
  }

  commands.set(windows.open, openWindowCodec);
  commands.set(windows.showModal, showModalCodec);
  commands.set(windows.closeWith, closeWindowCodec);
  commands.set(windows.params, windowParamsCodec);
  commands.set(zoom.set, setZoomCodec);
  commands.set(find.start, findCodec);
  commands.set(find.next, findNextCodec);
  commands.set(find.previous, findPreviousCodec);
  commands.set(find.stop, findStopCodec);
  commands.set(capture.protect, captureCodec);
  commands.set(menus.show, showMenuCodec);
  commands.set(dialogs.message, showMessageCodec);
  commands.set(shell.openExternal, openExternalCodec);
  // No SDK function names it: the generated backendActions call it, so the codec is its own key.
  commands.set(runActionCodec, runActionCodec);
  for (const action of [windows.focus, windows.minimize, windows.maximize, windows.restore, windows.setSize, windows.setTitle]) {
    commands.set(action, windowActionCodec);
  }

  for (const [command, codec] of [...taskbarCodecs, ...notificationCodecs]) {
    commands.set(command, codec);
  }

  const host = new FakeHost(commands, fingerprint);
  host.script(colorSchemeCodec, () => ({ kind: "value", value: undefined }));
  host.script(openWindowCodec, () => ({ kind: "value", value: undefined }));
  host.script(showModalCodec, () => ({ kind: "error", code: "dismissed", payload: undefined }));
  host.script(closeWindowCodec, () => ({ kind: "value", value: undefined }));
  host.script(windowParamsCodec, () => ({ kind: "value", value: null }));
  host.script(windowActionCodec, () => ({ kind: "value", value: undefined }));
  host.script(findCodec, () => ({ kind: "value", value: 0 }));
  host.script(findNextCodec, () => ({ kind: "value", value: { count: 0, index: 0 } }));
  host.script(findPreviousCodec, () => ({ kind: "value", value: { count: 0, index: 0 } }));
  host.script(findStopCodec, () => ({ kind: "value", value: undefined }));
  host.script(captureCodec, () => ({ kind: "value", value: false }));
  [...taskbarCodecs, ...notificationCodecs].forEach(([, codec]) => host.script(codec, () => ({ kind: "value", value: undefined })));
  const menuChoices = fakeMenus();
  host.script(showMenuCodec, request => menuChoices.answer(request));
  host.script(showMessageCodec, () => ({ kind: "error", code: "dismissed", payload: undefined }));
  host.script(openExternalCodec, () => ({ kind: "value", value: undefined }));
  host.script(runActionCodec, () => ({ kind: "value", value: undefined }));
  host.script(setZoomCodec, request => {
    host.zoomTo(Math.min(5, Math.max(0.25, (request as { readonly factor: number }).factor)));
    return { kind: "value", value: undefined };
  });
  for (const [codec, answer] of fileCodecs) {
    host.script(codec, request => answer(request) as Answer);
  }

  connectSpar(host, fingerprint);
  return {
    on: command => scriptFor(host, codecOf(commands, command)),
    calls: command => host.calls(codecOf(commands, command)) as never,
    stream: command => streamScriptFor(host, codecOf(commands, command)) as never,
    requestClose: request => host.requestClose(request ?? {}),
    closedWith: () => host.calls(closeWindowCodec).map(request => (request as { readonly value: unknown }).value),
    backendUpdate: update => host.backendUpdate(update ?? {}),
    zoom: factor => host.zoomTo(factor),
    systemEvent: name => host.systemEvent(name),
    taskbarAvailable: available => host.taskbarAvailable(available),
    taskbarCalls: () => taskbarCallsOf(codec => host.calls(codec)),
    blob: (bytes, contentType, name) => fakeBlob(bytes, contentType, name ?? null),
    file: (name, contents, access) => fakeFile(store, name, contents ?? "", access ?? "read"),
    contents: file => contentsOf(store, file),
    drop: (area, dropped) => dropOn(store, area, dropped),
    chooseMenuItem: label => menuChoices.choose(label),
    menus: () => shownMenus(host.calls(showMenuCodec)),
    opened: () => openedIn(store),
    ranActions: () => host.calls(runActionCodec).map(request => (request as { readonly id: string }).id),
  };
}

/**
 * The host's own `spar.openWindow`, as a host answers it: `{ kind, params }`, no value, `notOpened` with its reason. A
 * page test reads what the page opened with `spar.calls(windows.open)`; it succeeds until a test scripts otherwise.
 */
const openWindowCodec: CommandCodec = {
  contract: "spar",
  command: "openWindow",
  request: json => JSON.parse(json) as unknown,
  error: (code, payload) => JSON.stringify({ code, reason: (payload as { readonly reason?: string } | undefined)?.reason ?? "" }),
};

/**
 * The host's own `spar.showModal`, as a host answers it: `{ kind, params }`, the modal's value, `dismissed` without a
 * payload or `notOpened` with its reason. It gives `dismissed`, as a modal closed by its close button does, until a
 * test scripts otherwise.
 */
const showModalCodec: CommandCodec = {
  contract: "spar",
  command: "showModal",
  request: json => JSON.parse(json) as unknown,
  value: value => JSON.stringify(value ?? null),
  error: (code, payload) =>
    code === "dismissed"
      ? JSON.stringify({ code })
      : JSON.stringify({ code, reason: (payload as { readonly reason?: string } | undefined)?.reason ?? "" }),
};

/**
 * The host's own `spar.openExternal`, as a host answers it: `{ url, activation }`, no value, `notAllowed` or `failed` with
 * a reason. It succeeds until a test scripts it, such as `spar.on(shell.openExternal).fail("notAllowed", { reason })`.
 */
const openExternalCodec: CommandCodec = {
  contract: "spar",
  command: "openExternal",
  request: json => JSON.parse(json) as unknown,
  error: (code, payload) => {
    const reason = (payload as { readonly reason?: string } | undefined)?.reason;
    return JSON.stringify(reason === undefined ? { code } : { code, reason });
  },
};

/** The host's own `spar.runAction`, `{ id }`: it runs a C# action and answers with no value. */
const runActionCodec: CommandCodec = {
  contract: "spar",
  command: "runAction",
  request: json => JSON.parse(json) as unknown,
  error: code => JSON.stringify({ code }),
};

/**
 * The host's own `spar.showMessage`, as a host answers it: `{ title, text, kind, buttons, default, cancel }`, the label
 * chosen, or `dismissed`. It gives `dismissed` until a test scripts it, such as
 * `spar.on(dialogs.message).succeed("Delete")`; `spar.calls(dialogs.message)` reads the messages back.
 */
const showMessageCodec: CommandCodec = {
  contract: "spar",
  command: "showMessage",
  request: json => JSON.parse(json) as unknown,
  value: value => JSON.stringify({ button: value }),
  error: code => JSON.stringify({ code }),
};

/** The host's own `spar.closeWindow`: `{ value }`, no value; `spar.closedWith()` reads the values back. */
const closeWindowCodec: CommandCodec = {
  contract: "spar",
  command: "closeWindow",
  request: json => JSON.parse(json) as unknown,
};

/**
 * The host's own `spar.windowAction`, `{ action, … }`, no value: it succeeds. `spar.calls(windows.minimize)`, or of any
 * of the window's operations, lists every one the page asked for, in order, such as `{ action: "setSize", width, height }`;
 * `windows.close()` among them.
 */
/** The host's own `spar.setZoom`, `{ factor }`, no value: it succeeds and reports the factor, kept within 0.25 to 5. */
const setZoomCodec: CommandCodec = {
  contract: "spar",
  command: "setZoom",
  request: json => JSON.parse(json) as unknown,
};

const windowActionCodec: CommandCodec = {
  contract: "spar",
  command: "windowAction",
  request: json => JSON.parse(json) as unknown,
};

/** The host's own `spar.windowParams`: the params object, null until a test scripts `spar.on(windows.params).succeed(…)`. */
const windowParamsCodec: CommandCodec = {
  contract: "spar",
  command: "windowParams",
  value: value => JSON.stringify(value ?? null),
};

/**
 * The host's own `spar.find`, `{ text, matchCase }`: the count, as `{ count, index }` with the first match active. It
 * finds nothing until a test scripts `spar.on(find.start).succeed(3)`; `unavailable` takes its reason.
 */
const findCodec: CommandCodec = {
  contract: "spar",
  command: "find",
  request: json => JSON.parse(json) as unknown,
  value: value => JSON.stringify({ count: value as number, index: (value as number) > 0 ? 1 : 0 }),
  error: (code, payload) => JSON.stringify({ code, reason: (payload as { readonly reason?: string } | undefined)?.reason ?? "" }),
};

/** The host's own `spar.findNext` and `spar.findPrevious`: the matches, `{ count, index }`, none until a test scripts them. */
const findNextCodec: CommandCodec = {
  contract: "spar",
  command: "findNext",
  value: value => JSON.stringify(value),
  error: findCodec.error!,
};

const findPreviousCodec: CommandCodec = { ...findNextCodec, command: "findPrevious" };

/** The host's own `spar.findStop`, no value. */
const findStopCodec: CommandCodec = {
  contract: "spar",
  command: "findStop",
  error: findCodec.error!,
};

/**
 * The host's own `spar.setCaptureProtection`, `{ protect }`: whether it took effect, false (as on Linux) until a test
 * scripts `spar.on(capture.protect).succeed(true)`.
 */
const captureCodec: CommandCodec = {
  contract: "spar",
  command: "setCaptureProtection",
  request: json => JSON.parse(json) as unknown,
  value: value => JSON.stringify(value === true),
};

/** The host's own `spar.setColorScheme`, as a host answers it: the scheme's name, no value, `notSaved` without a payload. */
const colorSchemeCodec: CommandCodec = {
  contract: "spar",
  command: "setColorScheme",
  request: json => JSON.parse(json) as unknown,
  error: code => JSON.stringify({ code }),
};

function scriptFor<R, T, E extends ErrorCases>(host: FakeHost, codec: CommandCodec): Script<R, T, E> {
  const always = (answer: Answer): void => host.script(codec, () => answer);
  return {
    succeed: (...value: unknown[]) => always({ kind: "value", value: value[0] }),
    fail: (code: string, ...payload: unknown[]) => always({ kind: "error", code, payload: payload[0] }),
    failWith: error => always({ kind: "failure", error }),
    hang: () => always({ kind: "hang" }),
    answer: handler => host.script(codec, async request => answerOf(await handler(request as R, replies as never))),
  } as Script<R, T, E>;
}

function streamScriptFor(host: FakeHost, codec: CommandCodec): StreamScript<unknown, unknown, Record<string, unknown>> {
  if (codec.stream === undefined) {
    throw new TypeError(`fakeSpar: ${codec.contract}.${codec.command} is a call; script it with spar.on.`);
  }

  return {
    push: (...values: unknown[]) => host.streamItems(codec, values),
    gap: dropped => host.streamGap(codec, dropped),
    end: () => host.streamEnd(codec, { kind: "value", value: undefined }),
    fail: (code: string, ...payload: unknown[]) => host.streamEnd(codec, { kind: "error", code, payload: payload[0] }),
    failWith: error => host.streamEnd(codec, { kind: "failure", error }),
    get opened() {
      return host.calls(codec);
    },
  };
}

function codecOf(commands: ReadonlyMap<unknown, CommandCodec>, command: unknown): CommandCodec {
  const codec = commands.get(command);
  if (codec === undefined) {
    throw new TypeError("fakeSpar: this is not a command of the app's contracts. Pass one such as pages.get.");
  }

  return codec;
}

// A Reply is the Answer itself; the brand only keeps tests from building one by hand.
function reply(answer: Answer): Reply {
  return answer as unknown as Reply;
}

function answerOf(value: Reply): Answer {
  return value as unknown as Answer;
}

/** The host side of the fake: answers `hello` with `open`, runs the scripts, and confirms cancellations. */
class FakeHost implements BridgeChannel {
  readonly #byName = new Map<string, CommandCodec>();
  readonly #scripts = new Map<CommandCodec, Behaviour>();
  readonly #calls = new Map<CommandCodec, unknown[]>();
  readonly #inFlight = new Map<number, { settled: boolean }>();
  readonly #openStreams = new Map<number, { readonly codec: CommandCodec; sent: number }>();
  readonly #waitingItems = new Map<CommandCodec, unknown[][]>();
  readonly #closeAnswers = new Map<number, (outcome: GuardsOutcome) => void>();
  #closeSeq = 0;
  #revision = 0;
  readonly #fingerprint: string;
  #received: ((message: string) => void) | undefined;

  constructor(commands: ReadonlyMap<unknown, CommandCodec>, fingerprint: string) {
    for (const codec of commands.values()) {
      this.#byName.set(`${codec.contract}.${codec.command}`, codec);
    }

    this.#fingerprint = fingerprint;
  }

  listen(received: (message: string) => void): void {
    this.#received = received;
  }

  send(text: string): void {
    const decoded = decode(text);
    if (!decoded.ok) {
      throw new Error(`fakeSpar: the page sent a malformed message: ${decoded.reason}`);
    }

    const message = decoded.message;
    switch (message.type) {
      case "hello":
        this.#deliver({ type: "open", protocol: protocolVersion, doc: "fake-document", contracts: this.#fingerprint, payload: "" });
        break;
      case "call":
        this.#call(message);
        break;
      case "stream":
        this.#stream(message);
        break;
      case "cancel":
        this.#cancel(message.id!);
        break;
      case "close-answer":
        this.#closeAnswers.get(message.seq!)?.(closeOutcomeOf(message.payload));
        break;
      default:
        // ready and closing-done need no answer.
        break;
    }
  }

  requestClose(request: FakeCloseRequest): Promise<GuardsOutcome> {
    const seq = ++this.#closeSeq;
    const payload = JSON.stringify({ reason: request.reason ?? "user", automated: request.automated ?? false });
    return new Promise<GuardsOutcome>((resolve, reject) => {
      const signal = request.signal;
      const onAbort = (): void => {
        this.#closeAnswers.delete(seq);
        this.#deliver({ type: "close-ended", seq, payload: "" });
        reject(signal!.reason);
      };
      this.#closeAnswers.set(seq, outcome => {
        this.#closeAnswers.delete(seq);
        signal?.removeEventListener("abort", onAbort);
        resolve(outcome);
      });
      signal?.addEventListener("abort", onAbort, { once: true });
      this.#deliver({ type: "close-request", seq, payload });
    });
  }

  script(codec: CommandCodec, behaviour: Behaviour): void {
    this.#scripts.set(codec, behaviour);
  }

  calls(codec: CommandCodec): readonly unknown[] {
    return [...(this.#calls.get(codec) ?? [])];
  }

  #call(message: BridgeMessage): void {
    const id = message.id!;
    const name = `${message.contract}.${message.command}`;
    const codec = this.#byName.get(name);
    const behaviour = codec === undefined ? undefined : this.#scripts.get(codec);
    if (codec === undefined || behaviour === undefined) {
      console.error(`fakeSpar: the page called ${name}, which no test scripted.`);
      this.#fail(id, { kind: "rejected", code: "unknown-command", execution: "notStarted" });
      return;
    }

    const request = codec.request === undefined ? undefined : codec.request(message.payload);
    this.#record(codec, request);

    const flight = { settled: false };
    this.#inFlight.set(id, flight);
    void Promise.resolve()
      .then(() => behaviour(request))
      .then(answer => this.#answer(id, flight, codec, answer), (error: unknown) => {
        console.error(`fakeSpar: the script for ${name} threw:`, error);
        this.#settle(id, flight, () => this.#fail(id, { kind: "failed", code: "failed", execution: "unknown" }));
      });
  }

  #record(codec: CommandCodec, request: unknown): void {
    const list = this.#calls.get(codec) ?? [];
    list.push(request);
    this.#calls.set(codec, list);
  }

  #answer(id: number, flight: { settled: boolean }, codec: CommandCodec, answer: Answer): void {
    if (answer.kind === "hang") {
      return;
    }

    this.#settle(id, flight, () => {
      try {
        this.#deliver(this.#message(id, codec, answer));
      } catch (error) {
        // What a real host does when it cannot write a result (plan section 2c): the command ran, its result is lost.
        console.error(`fakeSpar: the scripted answer for ${codec.contract}.${codec.command} could not be written:`, error);
        this.#fail(id, { kind: "response", code: "serialization", execution: "completed" });
      }
    });
  }

  #message(id: number, codec: CommandCodec, answer: Exclude<Answer, { kind: "hang" }>): BridgeMessage {
    switch (answer.kind) {
      case "value":
        return { type: "result", id, ok: true, payload: codec.value === undefined ? "" : codec.value(answer.value) };
      case "error":
        return { type: "result", id, ok: false, payload: codec.error!(answer.code, answer.payload) };
      case "failure":
        return { type: "failure", id, ...answer.error, payload: "" };
    }
  }

  /** Values for the open streams of a command, or, before the page opens one, for the next one it opens. */
  streamItems(codec: CommandCodec, values: readonly unknown[]): void {
    const open = this.#openOf(codec);
    if (open.length === 0) {
      const waiting = this.#waitingItems.get(codec) ?? [];
      waiting.push([...values]);
      this.#waitingItems.set(codec, waiting);
      return;
    }

    for (const [id, stream] of open) {
      this.#deliverItems(id, stream, values);
    }
  }

  streamGap(codec: CommandCodec, dropped: number): void {
    for (const [id] of this.#openOf(codec)) {
      this.#deliver({ type: "items", id, dropped, payload: "[]" });
    }
  }

  /** Ends the open streams of a command: normally, with a declared error, or with a failure. */
  streamEnd(codec: CommandCodec, answer: Exclude<Answer, { kind: "hang" }>): void {
    for (const [id, stream] of this.#openOf(codec)) {
      this.#openStreams.delete(id);
      switch (answer.kind) {
        case "value":
          this.#deliver({ type: "end", id, ok: true, payload: "" });
          break;
        case "error":
          this.#deliver({ type: "end", id, ok: false, payload: codec.error!(answer.code, answer.payload) });
          break;
        case "failure":
          this.#deliver({ type: "failure", id, ...answer.error, itemsSent: stream.sent, payload: "" });
          break;
      }
    }
  }

  /** The page opened a stream: its request is recorded, and values pushed before it opened go to it. */
  #stream(message: BridgeMessage): void {
    const id = message.id!;
    const codec = this.#byName.get(`${message.contract}.${message.command}`);
    if (codec === undefined) {
      console.error(`fakeSpar: the page opened ${message.contract}.${message.command}, which the app does not have.`);
      this.#deliver({ type: "failure", id, kind: "rejected", code: "unknown-command", execution: "notStarted", itemsSent: 0, payload: "" });
      return;
    }

    this.#record(codec, codec.request === undefined ? undefined : codec.request(message.payload));
    const stream = { codec, sent: 0 };
    this.#openStreams.set(id, stream);
    for (const values of this.#waitingItems.get(codec)?.splice(0) ?? []) {
      this.#deliverItems(id, stream, values);
    }
  }

  #deliverItems(id: number, stream: { sent: number }, values: readonly unknown[]): void {
    const codec = this.#openStreams.get(id)!.codec;
    stream.sent += values.length;
    this.#deliver({ type: "items", id, payload: `[${values.map(value => codec.value!(value)).join(",")}]` });
  }

  #openOf(codec: CommandCodec): Array<[number, { readonly codec: CommandCodec; sent: number }]> {
    return [...this.#openStreams].filter(([, stream]) => stream.codec === codec);
  }

  /** The page gave up waiting: a call still running is stopped, and the backend confirms it. */
  #cancel(id: number): void {
    const stream = this.#openStreams.get(id);
    if (stream !== undefined) {
      this.#openStreams.delete(id);
      this.#deliver({ type: "failure", id, kind: "cancelled", code: "cancelled", execution: "stopped", itemsSent: stream.sent, payload: "" });
      return;
    }

    const flight = this.#inFlight.get(id);
    if (flight !== undefined) {
      this.#settle(id, flight, () => this.#fail(id, { kind: "cancelled", code: "cancelled", execution: "stopped" }));
    }
  }

  #settle(id: number, flight: { settled: boolean }, send: () => void): void {
    if (flight.settled) {
      return;
    }

    flight.settled = true;
    this.#inFlight.delete(id);
    send();
  }

  #fail(id: number, error: ScriptedFailure): void {
    this.#deliver({ type: "failure", id, ...error, payload: "" });
  }

  /** Answers arrive later, never inside the page's own send, as from a real host. */
  backendUpdate(update: FakeBackendUpdate): void {
    this.#revision++;
    const payload = JSON.stringify({ revision: this.#revision, time: new Date().toISOString(), types: [...(update.types ?? [])] });
    this.#deliver({ type: "event", name: "backend-updated", payload });
  }

  /** The window's zoom changed, as the host reports it. */
  zoomTo(factor: number): void {
    this.#deliver({ type: "event", name: "zoom", payload: JSON.stringify({ factor }) });
  }

  /** The window's taskbar availability, as the host sends it when the page opens. */
  taskbarAvailable(available: boolean): void {
    this.#deliver({ type: "event", name: "taskbar", payload: JSON.stringify({ available }) });
  }

  /** A power or session event, as the host sends it. */
  systemEvent(name: SystemEventName): void {
    this.#deliver({ type: "event", name: "system", payload: JSON.stringify({ event: name }) });
  }

  #deliver(message: BridgeMessage): void {
    const text = encode(message);
    queueMicrotask(() => this.#received?.(text));
  }
}

/** The page's `close-answer` payload, as the host reads it. */
function closeOutcomeOf(payload: string): GuardsOutcome {
  const parsed = JSON.parse(payload) as { readonly answer?: unknown; readonly question?: unknown };
  switch (parsed.answer) {
    case "close":
    case "keep":
    case "failed":
      return parsed.answer;
    case "ask":
      return { ask: String(parsed.question) };
    default:
      throw new Error(`fakeSpar: the page answered a close request with ${payload}.`);
  }
}
