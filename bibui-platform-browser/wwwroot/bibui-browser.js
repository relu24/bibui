// Bibui.Platform.Browser's half in the page: the canvases bibui draws on,
// their input, and the one requestAnimationFrame loop that draws them.
// BrowserWindow (C#) imports this module; a page that embeds bibui apps may
// import it too, for boot(). It touches nothing but the canvases it is given,
// and beside each one a hidden <textarea> that takes its keyboard: no global CSS.
//
// Served beside the app's _framework/ at _content/Bibui.Platform.Browser/.

// ── Booting .NET from a page ─────────────────────────────────────────────────

let booting = null;

/**
 * Loads the app's .NET runtime from the _framework/ next to this module's
 * _content/ folder, and runs its Main: for a page that embeds a bibui app it
 * did not start itself. Returns the runtime's API (getAssemblyExports, ...).
 * The same promise every time. An app whose own main.js starts .NET does not
 * need it.
 */
export function boot() {
  booting ??= (async () => {
    const { dotnet } = await import(new URL('../../_framework/dotnet.js', import.meta.url).href);
    const runtime = await dotnet.create();
    await runtime.runMain();
    return runtime;
  })();
  return booting;
}

// ── Canvases ─────────────────────────────────────────────────────────────────

// Records and their kinds, as BrowserInput.cs reads them.
const STRIDE = 7;
const MOVE = 1, DOWN = 2, UP = 3, WHEEL = 4, KEY_DOWN = 5, KEY_UP = 6, FOCUS_LOST = 7, PASTE = 8, TYPED = 9, COMPOSE = 10;

// Keys whose browser default (scrolling the page, going back) a focused canvas
// does not let through. Tab is not one: bibui does not move focus with it, so
// it leaves the canvas as it would any other element.
const KEPT = new Set(['Space', 'ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'PageUp', 'PageDown',
  'Home', 'End', 'Backspace', 'Delete', 'Enter', 'NumpadEnter']);

// The modifier bits BrowserKeys.cs reads: Shift 1, Ctrl 2, Alt 4, Meta 8.
const mods = e => (e.shiftKey ? 1 : 0) | (e.ctrlKey ? 2 : 0) | (e.altKey ? 4 : 0) | (e.metaKey ? 8 : 0);

// What the sink holds between inputs: never empty, so an on-screen keyboard's
// backspace has something to delete and says so (an empty field's says nothing).
const RESTING = ' ';

// The edits a beforeinput asks for that are keys: [code, modifier bits].
const EDIT_KEYS = {
  insertLineBreak: ['Enter', 0], insertParagraph: ['Enter', 0],
  deleteContentBackward: ['Backspace', 0], deleteContentForward: ['Delete', 0],
  deleteWordBackward: ['Backspace', 2], deleteWordForward: ['Delete', 2],
};

const canvases = new Map();   // handle -> state
let nextHandle = 1;

/** A window on the canvas with this element id: its handle, or 0 when there is no such canvas. */
export function attachById(id) {
  return attach(document.getElementById(id));
}

/** A window on this canvas element: its handle, or 0 when it is not a canvas. */
export function attach(canvas) {
  if (!(canvas instanceof HTMLCanvasElement)) return 0;
  const handle = nextHandle++;
  const s = {
    canvas, ctx: canvas.getContext('2d'), image: null, bytes: null,
    width: 0, height: 0, ratio: window.devicePixelRatio || 1, visible: true,
    records: [], strings: [], polled: [], pasted: null, cleanup: [], sink: null, caret: null, placeCaret: null,
  };
  canvases.set(handle, s);
  const on = (target, type, fn, options) => {
    target.addEventListener(type, fn, options);
    s.cleanup.push(() => target.removeEventListener(type, fn, options));
  };
  const push = (...r) => { while (r.length < STRIDE) r.push(0); s.records.push(...r); wake(); };
  const text = str => { s.strings.push(str); return s.strings.length - 1; };

  keepCssSize(canvas);

  // Size: the canvas's CSS size in device pixels. The backing store is set to
  // it when a frame of that size is presented, so the canvas is never cleared
  // and left blank in between.
  const measured = (w, h) => {
    w = Math.max(1, Math.round(w)); h = Math.max(1, Math.round(h));
    const ratio = window.devicePixelRatio || 1;
    if (w !== s.width || h !== s.height || ratio !== s.ratio) { s.width = w; s.height = h; s.ratio = ratio; wake(); }
  };
  const fromCss = () => { const r = canvas.getBoundingClientRect(), d = window.devicePixelRatio || 1; measured(r.width * d, r.height * d); };
  const resizes = new ResizeObserver(([entry]) => {
    const device = entry.devicePixelContentBoxSize?.[0];
    if (device) measured(device.inlineSize, device.blockSize);
    else { const d = window.devicePixelRatio || 1; measured(entry.contentRect.width * d, entry.contentRect.height * d); }
  });
  try { resizes.observe(canvas, { box: 'device-pixel-content-box' }); } catch { resizes.observe(canvas); }
  s.cleanup.push(() => resizes.disconnect());
  // devicePixelRatio changing (zoom, another monitor) with the CSS size the same.
  let ratioQuery = null;
  const onRatio = () => { fromCss(); watchRatio(); };
  const watchRatio = () => {
    ratioQuery?.removeEventListener('change', onRatio);
    ratioQuery = matchMedia(`(resolution: ${window.devicePixelRatio || 1}dppx)`);
    ratioQuery.addEventListener('change', onRatio);
  };
  watchRatio();
  s.cleanup.push(() => ratioQuery?.removeEventListener('change', onRatio));
  fromCss();

  // In the viewport: a canvas out of it draws nothing. Until the observer
  // first reports, it is what its rectangle says now.
  const r = canvas.getBoundingClientRect();
  s.visible = r.bottom > 0 && r.right > 0 && r.top < innerHeight && r.left < innerWidth;
  const sight = new IntersectionObserver(entries => {
    const visible = entries[entries.length - 1].isIntersecting;
    if (visible !== s.visible) { s.visible = visible; wake(); }
  });
  sight.observe(canvas);
  s.cleanup.push(() => sight.disconnect());

  // Pointer, in CSS pixels from the canvas's top left, with what pointed (0 a
  // mouse, 1 a finger, 2 a pen) and when, in ms on requestAnimationFrame's clock.
  // A finger is not a mouse: the runtime's TouchGesture makes it a tap, a scroll
  // or a drag, so the browser must not pan or zoom the page under it.
  if (getComputedStyle(canvas).touchAction === 'auto') canvas.style.touchAction = 'none';
  const at = e => { const r = canvas.getBoundingClientRect(); return [e.clientX - r.left, e.clientY - r.top]; };
  const kind = e => e.pointerType === 'touch' ? 1 : e.pointerType === 'pen' ? 2 : 0;
  const move = (x, y, m, k = 0, t = 0) => {
    // One move a frame is all the runtime keeps: the last one replaces an unread one.
    const n = s.records.length;
    if (n >= STRIDE && s.records[n - STRIDE] === MOVE && s.records[n - STRIDE + 5] === k) {
      s.records[n - STRIDE + 1] = x; s.records[n - STRIDE + 2] = y; s.records[n - STRIDE + 4] = m; s.records[n - STRIDE + 6] = t; wake();
    }
    else push(MOVE, x, y, -1, m, k, t);
  };
  on(canvas, 'pointermove', e => move(...at(e), mods(e), kind(e), e.timeStamp));
  on(canvas, 'pointerdown', e => {
    canvas.setPointerCapture?.(e.pointerId);
    place(e);
    // A tap with the sink focused but its keyboard put away (Android's back) brings it back.
    if (e.pointerType !== 'mouse' && document.activeElement === sink) refocus();
    else sink.focus({ preventScroll: true });
    push(DOWN, ...at(e), e.button, mods(e), kind(e), e.timeStamp);
    e.preventDefault();   // no text selection, no focus moved by the press itself
  });
  on(canvas, 'pointerup', e => {
    push(UP, ...at(e), e.button, mods(e), kind(e), e.timeStamp);
    // iOS opens its keyboard only for a focus in a gesture it trusts; the end of a tap is one.
    // The frames the tap is owed are drawn now, inside it, so a field the tap opens has
    // said so (setTextInput) before the sink is focused.
    settle();
    if (document.activeElement !== sink) sink.focus({ preventScroll: true });
  });
  // The browser took the pointer: a finger's gesture is dropped (button -1), a mouse's press let go.
  on(canvas, 'pointercancel', e => push(UP, ...at(e), kind(e) === 1 ? -1 : e.button, mods(e), kind(e), e.timeStamp));
  // Off the canvas, the pointer is over nothing of it, so nothing stays hot.
  on(canvas, 'pointerleave', e => { if (e.pointerType !== 'touch' && !canvas.hasPointerCapture?.(e.pointerId)) move(-1e4, -1e4, 0); });
  on(canvas, 'contextmenu', e => e.preventDefault());
  // The wheel scrolls the page, unless the canvas has focus.
  on(canvas, 'wheel', e => {
    if (!focused()) return;
    e.preventDefault();
    push(WHEEL, ...at(e), e.deltaX, e.deltaY, e.deltaMode, mods(e));
  }, { passive: false });

  // The keyboard. A canvas is not editable, so the browser composes nothing
  // into it: no dead keys, no IME, no on-screen keyboard. A hidden textarea
  // beside it, the sink, holds focus for it instead, and what is typed into it
  // comes out as records: a key-down that types its character as before, text
  // the browser composed (a dead key's accent, an IME's word, a phone
  // keyboard's letters) as TYPED, and a composition in progress as COMPOSE,
  // which the field draws in its text. The sink keeps nothing: it is put back
  // to RESTING after each input. Its keyboard opens only while a field edits
  // (setTextInput), and it sits at that field's caret.
  if (!canvas.hasAttribute('tabindex')) canvas.tabIndex = 0;
  const sink = s.sink = document.createElement('textarea');
  Object.assign(sink, { tabIndex: -1, spellcheck: false, autocomplete: 'off', value: RESTING });
  sink.setAttribute('autocapitalize', 'off');
  sink.setAttribute('autocorrect', 'off');
  sink.setAttribute('aria-hidden', 'true');
  // No keyboard until a field edits.
  sink.inputMode = 'none';
  // Fixed at the editing field's caret, so an IME's candidates show there (where
  // the canvas was last pressed, while no field edits); 16px, or iOS zooms the
  // page to it. Never seen: the field draws a composition in its own text.
  sink.style.cssText = 'position:fixed;left:0;top:0;width:1px;height:1.4em;margin:0;padding:0;border:0;outline:0;'
    + 'resize:none;overflow:hidden;white-space:pre;font:16px/1.4 system-ui,sans-serif;opacity:0;'
    + 'color:transparent;background:transparent;caret-color:transparent;pointer-events:none;z-index:2147483647;';
  canvas.after(sink);
  s.cleanup.push(() => sink.remove());

  const put = (x, y, height) => {
    sink.style.left = `${Math.max(0, Math.min(x, innerWidth - 8))}px`;
    sink.style.top = `${Math.max(0, Math.min(y, innerHeight - 24))}px`;
    sink.style.height = height > 0 ? `${height}px` : '1.4em';
  };
  const place = e => { if (!s.caret) put(e.clientX, e.clientY, 0); };
  // The caret is in the canvas's CSS pixels; the sink is in the viewport's, which move as the page scrolls.
  s.placeCaret = () => {
    if (!s.caret) return;
    const r = canvas.getBoundingClientRect(), [x, y, , h] = s.caret;
    put(r.left + x, r.top + y, h);
  };
  on(window, 'scroll', s.placeCaret, { capture: true, passive: true });
  on(window, 'resize', s.placeCaret);
  const focused = () => document.activeElement === sink || document.activeElement === canvas;
  // The canvas, focused by a tab or the page's focus(), hands it to the sink.
  on(canvas, 'focus', () => sink.focus({ preventScroll: true }));
  // Focus between the two of them is still the canvas's; leaving both loses it.
  let refocusing = false;
  const lost = e => { if (!refocusing && e.relatedTarget !== canvas && e.relatedTarget !== sink) push(FOCUS_LOST); };
  on(canvas, 'blur', lost);
  on(sink, 'blur', lost);
  const refocus = s.refocus = () => { refocusing = true; sink.blur(); sink.focus({ preventScroll: true }); refocusing = false; };

  let composing = false;
  let composeFrom = 0, composeTail = 0;   // the sink's text before and after the composition, in UTF-16 units
  const rest = () => {
    if (composing) return;
    sink.value = RESTING;
    sink.setSelectionRange(RESTING.length, RESTING.length);
  };
  const typed = str => { if (str) push(TYPED, text(str)); };
  const tap = (code, bits) => {
    push(KEY_DOWN, text(code), text(code), bits, 0, 0);
    push(KEY_UP, text(code), bits);
  };
  // A composition as it stands: its text and the IME's caret (or the part it converts) in it.
  const compose = (str, from, to) => push(COMPOSE, text(str), from, to);
  // Read from the sink, once the browser has written the composition into it.
  const composed = () => {
    const v = sink.value, end = v.length - composeTail;
    if (end < composeFrom) return;
    const at = i => Math.max(0, Math.min(i - composeFrom, end - composeFrom));
    compose(v.slice(composeFrom, end), at(sink.selectionStart), at(sink.selectionEnd));
  };

  on(sink, 'keydown', e => {
    // An IME's or on-screen keyboard's key: what it types comes as a composition or an input.
    if (composing || e.isComposing || e.keyCode === 229 || e.key === 'Unidentified') return;
    const altGraph = !!e.getModifierState?.('AltGraph');
    const shortcut = (e.ctrlKey || e.metaKey) && !altGraph;
    // Ctrl+V and Cmd+V: the browser fires 'paste' with the text, below.
    if (shortcut && e.code === 'KeyV') return;
    push(KEY_DOWN, text(e.code), text(e.key), mods(e), altGraph ? 1 : 0, e.repeat ? 1 : 0);
    const types = !shortcut && [...e.key].length === 1;
    // A key that types is typed here, so the browser must not type it into the sink too.
    // A dead key is let through: the browser starts a composition with it.
    if (shortcut ? e.code === 'KeyA' : (types || KEPT.has(e.code))) e.preventDefault();
  });
  on(sink, 'keyup', e => {
    if (composing || e.isComposing || e.keyCode === 229 || e.key === 'Unidentified') return;
    push(KEY_UP, text(e.code), mods(e));
  });
  on(sink, 'paste', e => {
    const pasted = e.clipboardData?.getData('text/plain');
    e.preventDefault();
    if (pasted) push(PASTE, text(pasted));
  });

  on(sink, 'compositionstart', () => {
    composing = true;
    composeFrom = sink.selectionStart;
    composeTail = sink.value.length - sink.selectionEnd;
  });
  // Before the browser writes it into the sink: its text, the IME's caret at its end
  // until the input after it says where.
  on(sink, 'compositionupdate', e => compose(e.data ?? '', (e.data ?? '').length, (e.data ?? '').length));
  // The composition ends, then what it committed is typed: the runtime's order.
  on(sink, 'compositionend', e => {
    composing = false;
    compose('', 0, 0);
    typed(e.data);
    // Not inside the event: some browsers are still writing the composition into the sink.
    setTimeout(rest);
  });
  // What the browser is about to do to the sink, said before it does it: the
  // phone keyboards' way. Text and the edits that are keys are taken here and
  // the sink is left as it is; a composition's own steps are the browser's.
  on(sink, 'beforeinput', e => {
    const type = e.inputType;
    // One it cannot stop is left to happen, and read from the sink after (input, below).
    if (composing || e.isComposing || /Composition/.test(type) || !e.cancelable) return;
    e.preventDefault();
    if (type === 'insertText') typed(e.data);
    else if (EDIT_KEYS[type]) tap(...EDIT_KEYS[type]);
    // The rest changes nothing: undo of the sink's own history, a drop, a cut, and an
    // autocorrection, which would replace text the sink never held.
  });
  // Old WebKit's event for typed text, for a browser that has no beforeinput.
  on(sink, 'textInput', e => {
    if (composing || 'onbeforeinput' in sink) return;
    e.preventDefault();
    typed(e.data);
  });
  // Whatever still reached the sink: what is in it beside RESTING was typed,
  // and RESTING gone is a backspace.
  on(sink, 'input', e => {
    if (composing || e.isComposing) { if (composing) composed(); return; }
    const v = sink.value;
    if (v.startsWith(RESTING)) typed(v.slice(RESTING.length));
    else if (v.length < RESTING.length) tap('Backspace', 0);
    else typed(v);
    rest();
  });

  s.detach = () => {
    for (const undo of s.cleanup) undo();
    canvas.style.cursor = '';
  };
  return handle;
}

// A canvas with no CSS size of its own is as large as its backing store: set
// to device pixels at a ratio of 2, it would double, and the next measure
// double it again. Such a canvas keeps the CSS size it had when it was opened.
function keepCssSize(canvas) {
  const { width, height } = canvas;
  const before = canvas.getBoundingClientRect();
  canvas.width = width + 7; canvas.height = height + 7;
  const after = canvas.getBoundingClientRect();
  canvas.width = width; canvas.height = height;
  if (after.width !== before.width) canvas.style.width = `${before.width}px`;
  if (after.height !== before.height) canvas.style.height = `${before.height}px`;
}

/** Lets go of the canvas: its listeners and observers go, and it keeps its last frame. */
export function detach(handle) {
  canvases.get(handle)?.detach();
  canvases.delete(handle);
}

/** The canvas's state and the input since the last poll, as BrowserInput.cs reads them. */
export function poll(handle) {
  const s = canvases.get(handle);
  if (!s) return [0, 1, 1, 1, 0];
  const count = s.records.length / STRIDE;
  const data = [s.visible ? 1 : 0, s.width, s.height, s.ratio, count, ...s.records];
  s.records.length = 0;
  s.polled = s.strings;
  s.strings = [];
  return data;
}

/** The strings the last poll's records index. */
export function strings(handle) {
  return canvases.get(handle)?.polled ?? [];
}

/** Puts a frame (RGBA, straight alpha) on the canvas, setting its backing store to the frame's size. */
export function present(handle, span, width, height) {
  const s = canvases.get(handle);
  if (!s) return;
  if (!s.image || s.image.width !== width || s.image.height !== height) {
    s.image = new ImageData(width, height);
    s.bytes = new Uint8Array(s.image.data.buffer);   // copyTo takes a Uint8Array, not the clamped one
  }
  span.copyTo(s.bytes);   // the one copy out of the WebAssembly heap
  if (s.canvas.width !== width) s.canvas.width = width;
  if (s.canvas.height !== height) s.canvas.height = height;
  s.ctx.putImageData(s.image, 0, 0);
}

/**
 * The field that takes typing, after a frame: while one does (on), a phone's
 * keyboard opens and the sink sits at its caret (x, y, width, height, in the
 * canvas's CSS pixels), so an IME's candidates show beside it; its Enter
 * reads as a line break or as done. Off, no keyboard opens. A hardware
 * keyboard types either way.
 */
export function setTextInput(handle, on, x, y, width, height, multiline) {
  const s = canvases.get(handle);
  if (!s?.sink) return;
  const sink = s.sink;
  s.caret = on ? [x, y, width, height] : null;
  s.placeCaret();
  sink.enterKeyHint = multiline ? 'enter' : 'done';
  const mode = on ? 'text' : 'none';
  if (sink.inputMode === mode) return;
  sink.inputMode = mode;
  // A phone reads inputmode as the sink is focused: focused again, its keyboard opens or
  // goes. In a tap (settle), that focus is in the gesture iOS wants for opening one.
  if (document.activeElement === sink) s.refocus();
}

/** The pointer's shape over the canvas: a CSS cursor, or '' for the default. */
export function setCursor(handle, css) {
  const s = canvases.get(handle);
  if (s) s.canvas.style.cursor = css;
}

/** Copies text to the system clipboard, when the page may. */
export function writeClipboard(text) {
  navigator.clipboard?.writeText(text).catch(() => {});
}

// ── The loop ─────────────────────────────────────────────────────────────────

let tick = null;        // BrowserWindow's: draws what is owed; true when more is
let scheduled = false;
let woken = false;
let ticking = false;

/** Starts the loop with BrowserWindow's tick. */
export function start(fn) {
  tick = fn;
  wake();
}

/** Asks for a frame: input arrived, a canvas changed, or a runtime asked for frames. */
export function wake() {
  woken = true;
  if (scheduled || ticking || !tick) return;
  scheduled = true;
  requestAnimationFrame(frame);
}

/**
 * Draws the frames owed now, a few at most, inside the event that calls it:
 * a tap's frames, so a field it opens asks for the keyboard (setTextInput)
 * while the tap's gesture lasts. Not a display refresh: the time is -1.
 */
function settle() {
  if (!tick || ticking) return;
  let more = false;
  ticking = true;
  try { for (let i = 0; i < 3 && (more = tick(-1)); i++); }
  catch (err) { console.error('bibui: the frame loop failed, and stops', err); tick = null; more = false; }
  finally { ticking = false; }
  // What is still owed, the loop draws on the next refresh.
  if (more || woken) { woken = false; wake(); }
}

function frame(now) {
  scheduled = false;
  woken = false;
  let more = false;
  ticking = true;
  try { more = tick(now); }
  catch (err) {
    // .NET is gone (it exited, or failed): nothing can draw, so the loop stops.
    console.error('bibui: the frame loop failed, and stops', err);
    tick = null;
    more = woken = false;
  }
  finally { ticking = false; }
  // Woken during the tick (a runtime asked for frames, input arrived): draw again too.
  if (more || woken) { woken = false; scheduled = true; requestAnimationFrame(frame); }
}
