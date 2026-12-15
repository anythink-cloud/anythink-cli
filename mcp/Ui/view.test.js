const { test, mock } = require("node:test");
const assert = require("node:assert");
const { chooseMode, acceptFrameMessage, createBridge, createView } = require("./view.js");

const dashboard = "https://dash.example.com";
const transfer = n => `${dashboard}/org/1/auth/transfer?transfer_token=t${n}`;

function fakeDocument() {
  const make = tag => ({
    tag,
    attributes: {},
    children: [],
    listeners: {},
    style: {},
    hidden: false,
    disabled: false,
    contentWindow: { posted: [], postMessage(message, origin) { this.posted.push({ message, origin }); } },
    setAttribute(name, value) { this.attributes[name] = value; },
    append(...nodes) { this.children.push(...nodes); },
    replaceChildren(...nodes) { this.children = nodes; },
    addEventListener(type, listener) { this.listeners[type] = listener; },
    click() { return this.listeners.click(); },
  });
  const root = make("div");
  return { root, documentElement: { clientWidth: 400 }, createElement: make, getElementById: id => (id === "root" ? root : null) };
}

const all = node => (typeof node === "string" ? [] : [node, ...node.children.flatMap(all)]);
const find = (root, tag) => all(root).find(n => n.tag === tag);
const text = node => (typeof node === "string" ? node : node.children.map(text).join(" "));

function fakeHost({ frameDomains = [dashboard], displayModes = ["inline", "fullscreen"], toolName = "data_list", context = {}, failOpen, failFrom = 1, errors = {}, signedIn = true, unanswered = [], firstLink = 1 } = {}) {
  const sent = [];
  let deliver;
  let links = firstLink - 1;
  const answer = msg => {
    if (msg.method === "ui/initialize")
      return {
        protocolVersion: "2026-01-26",
        hostCapabilities: { sandbox: { csp: { frameDomains } } },
        hostContext: { displayMode: "inline", availableDisplayModes: displayModes, ...(toolName && { toolInfo: { tool: { name: toolName } } }), ...context },
      };
    if (msg.method === "tools/call") {
      links++;
      if (failOpen && links >= failFrom) return { isError: true, content: [{ type: "text", text: failOpen }] };
      const link = { url: transfer(links), origin: dashboard, target: "dashboard", signedIn };
      return { content: [{ type: "text", text: JSON.stringify(link) }] };
    }
    if (msg.method === "ui/request-display-mode") return { mode: msg.params.mode };
    return {};
  };
  const bridge = createBridge(
    msg => {
      sent.push(msg);
      if (msg.id === undefined || !msg.method || unanswered.includes(msg.method)) return;
      const reply = errors[msg.method] ? { error: { code: -32000, message: errors[msg.method] } } : { result: answer(msg) };
      queueMicrotask(() => deliver({ jsonrpc: "2.0", id: msg.id, ...reply }));
    },
    listener => { deliver = listener; });
  const notify = (method, params) => deliver({ jsonrpc: "2.0", method, params });
  return { bridge, sent, notify, methods: () => sent.map(m => m.method) };
}

async function shownView(options = {}) {
  const host = fakeHost(options);
  const doc = fakeDocument();
  doc.hidden = options.hidden;
  const view = createView(host.bridge, doc, options.Channel);
  const started = view.start();
  host.notify("ui/notifications/tool-input", { arguments: { entity: "orders", project: "p1" } });
  host.notify("ui/notifications/tool-result", options.toolResult || { content: [{ type: "text", text: "ok" }] });
  await started;
  return { host, doc, view };
}

test("frames when the host allows the link's origin", async () => {
  assert.strictEqual(chooseMode({ url: `${dashboard}/x`, origin: dashboard, target: "dashboard", signedIn: true }, [dashboard]), "frame");

  const { doc } = await shownView();
  const frame = find(doc.root, "iframe");
  assert.ok(frame);
  assert.strictEqual(frame.attributes.src, `${dashboard}/org/1/auth/transfer?transfer_token=t1`);
  assert.strictEqual(frame.attributes.sandbox, "allow-scripts allow-same-origin allow-forms allow-popups");
  assert.strictEqual(frame.attributes.referrerpolicy, "no-referrer");
});

test("shows the button when the host allows no frames or another origin", async () => {
  const link = { url: `${dashboard}/x`, origin: dashboard, target: "dashboard" };
  assert.strictEqual(chooseMode(link, undefined), "button");
  assert.strictEqual(chooseMode(link, []), "button");
  assert.strictEqual(chooseMode(link, ["https://other.example.com"]), "button");

  const { doc } = await shownView({ frameDomains: null });
  assert.strictEqual(find(doc.root, "iframe"), undefined);
  assert.strictEqual(text(find(doc.root, "button")), "Open in Anythink");
  assert.match(text(doc.root), /Claude can't show the dashboard here, so it opens in your browser\./);
});

test("shows the message when ui_open failed", async () => {
  assert.strictEqual(chooseMode({ error: "There's no view for this tool." }, [dashboard]), "message");

  const { doc } = await shownView({ failOpen: "That page isn't available." });
  assert.strictEqual(find(doc.root, "iframe"), undefined);
  assert.strictEqual(find(doc.root, "button"), undefined);
  assert.strictEqual(text(doc.root).trim(), "That page isn't available.");
});

test("shows the message when the host refuses the ui_open call", async () => {
  const { doc } = await shownView({ errors: { "tools/call": "Tool call denied" } });
  assert.strictEqual(find(doc.root, "iframe"), undefined);
  assert.strictEqual(text(doc.root).trim(), "Tool call denied");
});

test("never frames account pages, even when their origin is allowed", () => {
  const account = "https://my.example.com";
  assert.strictEqual(chooseMode({ url: `${account}/accounts/1`, origin: account, target: "account" }, [account]), "button");
  assert.strictEqual(chooseMode({ url: `${account}/accounts/1`, origin: account }, [account]), "button");
});

test("ignores messages from other origins, from \"null\", and of unknown types", () => {
  const event = (origin, data) => ({ origin, data });
  assert.deepStrictEqual(acceptFrameMessage(event(dashboard, { type: "open-in-new-tab", path: "/org/1/x" }), dashboard), { type: "open-in-new-tab", path: "/org/1/x" });
  assert.deepStrictEqual(acceptFrameMessage(event(dashboard, { type: "exit-management" }), dashboard), { type: "exit-management" });
  assert.deepStrictEqual(acceptFrameMessage(event(dashboard, { type: "navigation", url: "x" }), dashboard), { type: "navigation" });
  assert.strictEqual(acceptFrameMessage(event("https://evil.example.com", { type: "exit-management" }), dashboard), null);
  assert.strictEqual(acceptFrameMessage(event("null", { type: "exit-management" }), "null"), null);
  assert.strictEqual(acceptFrameMessage(event(dashboard, { type: "steal" }), dashboard), null);
  assert.strictEqual(acceptFrameMessage(event(dashboard, "exit-management"), dashboard), null);
  assert.strictEqual(acceptFrameMessage(event(dashboard, null), dashboard), null);
  assert.strictEqual(acceptFrameMessage(event(dashboard, { type: "exit-management" }), null), null);
});

test("navigation messages keep only a path that starts with /", () => {
  const event = data => ({ origin: dashboard, data });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "navigation", path: "/org/1/entities/orders" }), dashboard), { type: "navigation", path: "/org/1/entities/orders" });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "navigation", path: "https://evil.example.com/x" }), dashboard), { type: "navigation" });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "navigation", path: 5 }), dashboard), { type: "navigation" });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "exit-management", path: "/org/1/x" }), dashboard), { type: "exit-management" });
});

test("bridge pairs responses by id and ignores unknown ids", async () => {
  const sent = [];
  let deliver;
  const bridge = createBridge(msg => sent.push(msg), listener => { deliver = listener; });
  const first = bridge.request("a", { n: 1 });
  const second = bridge.request("b", { n: 2 });
  assert.deepStrictEqual(sent.map(m => [m.jsonrpc, m.method, m.params.n]), [["2.0", "a", 1], ["2.0", "b", 2]]);
  assert.notStrictEqual(sent[0].id, sent[1].id);

  deliver({ jsonrpc: "2.0", id: 999, result: "stray" });
  deliver("not json-rpc");
  deliver(null);
  deliver({ jsonrpc: "2.0", id: sent[1].id, error: { code: -32000, message: "denied" } });
  deliver({ jsonrpc: "2.0", id: sent[0].id, result: "one" });

  assert.strictEqual(await first, "one");
  await assert.rejects(second, /denied/);

  bridge.notify("n", { x: 1 });
  assert.deepStrictEqual(sent[2], { jsonrpc: "2.0", method: "n", params: { x: 1 } });
  deliver({ jsonrpc: "2.0", id: 7, method: "ui/resource-teardown", params: { reason: "closed" } });
  assert.deepStrictEqual(sent[3], { jsonrpc: "2.0", id: 7, result: {} });
});

test("initializes with the spec handshake and asks ui_open for the tool that ran", async () => {
  const { host } = await shownView();
  const [init, initialized, size, call] = host.sent;
  assert.strictEqual(init.method, "ui/initialize");
  assert.strictEqual(init.params.protocolVersion, "2026-01-26");
  assert.deepStrictEqual(init.params.appCapabilities, { availableDisplayModes: ["inline", "fullscreen"] });
  assert.ok(init.params.appInfo.name);
  assert.strictEqual(initialized.method, "ui/notifications/initialized");
  assert.strictEqual(initialized.id, undefined);
  assert.strictEqual(size.method, "ui/notifications/size-changed");
  assert.deepStrictEqual(call.params, { name: "ui_open", arguments: { tool: "data_list", arguments: { entity: "orders", project: "p1" } } });
});

test("button click asks for a fresh link before opening", async () => {
  const { host, doc } = await shownView({ frameDomains: [] });
  const before = host.sent.length;

  await find(doc.root, "button").click();

  const after = host.sent.slice(before);
  assert.deepStrictEqual(after.map(m => m.method), ["tools/call", "ui/open-link"]);
  assert.deepStrictEqual(after[0].params, { name: "ui_open", arguments: { tool: "data_list", arguments: { entity: "orders", project: "p1" } } });
  assert.deepStrictEqual(after[1].params, { url: `${dashboard}/org/1/auth/transfer?transfer_token=t2` });
});

test("button shows the message when a fresh link can't be made", async () => {
  const { host, doc } = await shownView({ frameDomains: [], failOpen: "This connection covers one project only.", failFrom: 2 });

  await find(doc.root, "button").click();

  assert.notStrictEqual(host.methods().at(-1), "ui/open-link");
  assert.strictEqual(find(doc.root, "button"), undefined);
  assert.strictEqual(text(doc.root).trim(), "This connection covers one project only.");
});

test("open-in-new-tab asks ui_open for that path in the same project, then opens it", async () => {
  const { host, view } = await shownView();
  const before = host.sent.length;

  await view.frameMessage({ origin: dashboard, data: { type: "open-in-new-tab", path: "/org/1/workflows/9" } });

  const after = host.sent.slice(before);
  assert.deepStrictEqual(after.map(m => m.method), ["tools/call", "ui/open-link"]);
  assert.deepStrictEqual(after[0].params.arguments, { tool: "data_list", arguments: { entity: "orders", project: "p1" }, path: "/org/1/workflows/9" });
});

test("frame messages from another origin do nothing", async () => {
  const { host, doc, view } = await shownView();
  const before = host.sent.length;

  await view.frameMessage({ origin: "https://evil.example.com", data: { type: "open-in-new-tab", path: "/org/1/x" } });
  await view.frameMessage({ origin: "https://evil.example.com", data: { type: "exit-management" } });
  await view.frameMessage({ origin: dashboard, data: { type: "navigation", url: `${dashboard}/org/1/y` } });

  assert.strictEqual(host.sent.length, before);
  assert.ok(find(doc.root, "iframe"));
});

test("exit-management replaces the frame with the button", async () => {
  const { host, doc, view } = await shownView();

  await view.frameMessage({ origin: dashboard, data: { type: "exit-management" } });

  assert.strictEqual(find(doc.root, "iframe"), undefined);
  assert.strictEqual(text(find(doc.root, "button")), "Open in Anythink");
  assert.match(text(doc.root), /Your dashboard session ended\./);
  const before = host.sent.length;
  await view.frameMessage({ origin: dashboard, data: { type: "open-in-new-tab", path: "/org/1/x" } });
  assert.strictEqual(host.sent.length, before);
});

test("expand asks for fullscreen and hides once there", async () => {
  const { host, doc } = await shownView();
  const expand = all(doc.root).find(n => n.tag === "button" && text(n) === "Expand");
  assert.strictEqual(expand.hidden, false);

  await expand.click();

  assert.deepStrictEqual(host.sent.at(-1).params, { mode: "fullscreen" });
  assert.strictEqual(host.sent.at(-1).method, "ui/request-display-mode");
  assert.strictEqual(expand.hidden, true);
  host.notify("ui/notifications/host-context-changed", { displayMode: "inline" });
  assert.strictEqual(expand.hidden, false);
});

test("expand is hidden when the host doesn't offer fullscreen", async () => {
  const { doc } = await shownView({ displayModes: ["inline"] });
  const expand = all(doc.root).find(n => n.tag === "button" && text(n) === "Expand");
  assert.strictEqual(expand.hidden, true);
});

test("script inlines safely", () => {
  const source = require("node:fs").readFileSync(require.resolve("./view.js"), "utf8");
  assert.doesNotMatch(source, /<\/script/i);
});

const sizeReports = host => host.sent.filter(m => m.method === "ui/notifications/size-changed").map(m => m.params);

test("inline view with a flexible height gets a usable height and reports it", async () => {
  for (const [dims, height] of [[{ width: 400, maxHeight: 600 }, 600], [{ width: 400 }, 640], [{ maxHeight: 900 }, 640], [undefined, 640]]) {
    const { host, doc } = await shownView({ context: { containerDimensions: dims } });
    assert.strictEqual(doc.root.style.height, `${height}px`);
    assert.deepStrictEqual(sizeReports(host).at(-1), { width: 400, height });
  }
});

test("button and message pages are 160px tall and say so, whatever height the host offers", async () => {
  for (const dims of [{ maxHeight: 500 }, { height: 1280, width: 1460 }, undefined]) {
    for (const options of [{ frameDomains: [] }, { failOpen: "That page isn't available." }]) {
      const { host, doc } = await shownView({ ...options, context: { containerDimensions: dims } });
      assert.strictEqual(doc.root.style.height, "160px");
      assert.deepStrictEqual(sizeReports(host).at(-1), { width: 400, height: 160 });
    }
  }
});

test("button and message sit at the top of the view", () => {
  const html = require("node:fs").readFileSync(require.resolve("./view.html"), "utf8");
  assert.match(html.match(/\.panel\{[^}]*\}/)[0], /justify-content:flex-start/);
});

test("the view shrinks to 160px when the dashboard session ends", async () => {
  const { host, doc, view } = await shownView({ context: { containerDimensions: { maxHeight: 600 } } });
  assert.strictEqual(doc.root.style.height, "600px");
  await view.frameMessage({ origin: dashboard, data: { type: "exit-management" } });
  assert.strictEqual(doc.root.style.height, "160px");
  assert.deepStrictEqual(sizeReports(host).at(-1), { width: 400, height: 160 });
});

test("fixed height and fullscreen keep the host's height", async () => {
  const fixed = await shownView({ context: { containerDimensions: { height: 500, width: 400 } } });
  assert.strictEqual(fixed.doc.root.style.height, "");
  assert.deepStrictEqual(sizeReports(fixed.host), []);
  const full = await shownView({ context: { displayMode: "fullscreen", containerDimensions: { maxHeight: 600 } } });
  assert.strictEqual(full.doc.root.style.height, "");
  assert.deepStrictEqual(sizeReports(full.host), []);
});

test("height is re-applied when the host context changes", async () => {
  const { host, doc } = await shownView({ context: { containerDimensions: { maxHeight: 600 } } });
  host.notify("ui/notifications/host-context-changed", { displayMode: "fullscreen" });
  assert.strictEqual(doc.root.style.height, "");
  host.notify("ui/notifications/host-context-changed", { displayMode: "inline", containerDimensions: { maxHeight: 300 } });
  assert.strictEqual(doc.root.style.height, "300px");
  assert.deepStrictEqual(sizeReports(host).at(-1), { width: 400, height: 300 });
});

test("without toolInfo the tool name comes from the tool result's _meta", async () => {
  const { host } = await shownView({ toolName: null, toolResult: { content: [], _meta: { "anythink/tool": "workflows_get" } } });
  const call = host.sent.find(m => m.method === "tools/call");
  assert.strictEqual(call.params.arguments.tool, "workflows_get");
});

test("toolInfo wins over the tool result's _meta", async () => {
  const { host } = await shownView({ toolResult: { content: [], _meta: { "anythink/tool": "workflows_get" } } });
  assert.strictEqual(host.sent.find(m => m.method === "tools/call").params.arguments.tool, "data_list");
});

test("with no tool name at all the view shows a message and asks for no link", async () => {
  const { host, doc } = await shownView({ toolName: null });
  assert.strictEqual(host.methods().includes("tools/call"), false);
  assert.strictEqual(find(doc.root, "iframe"), undefined);
  assert.strictEqual(text(doc.root).trim(), "There's no view for this tool.");
});

test("a cancelled tool shows a message instead of the loading skeleton", { timeout: 2000 }, async () => {
  const host = fakeHost();
  const doc = fakeDocument();
  const started = createView(host.bridge, doc).start();
  host.notify("ui/notifications/tool-input", { arguments: {} });
  host.notify("ui/notifications/tool-cancelled", { reason: "user" });
  await started;
  assert.strictEqual(host.methods().includes("tools/call"), false);
  assert.strictEqual(text(doc.root).trim(), "The request was cancelled, so there's nothing to show.");
});

test("a refused ui/initialize shows a message", { timeout: 2000 }, async () => {
  const host = fakeHost({ errors: { "ui/initialize": "Not supported" } });
  const doc = fakeDocument();
  await createView(host.bridge, doc).start();
  assert.strictEqual(host.methods().includes("ui/notifications/initialized"), false);
  assert.strictEqual(text(doc.root).trim(), "Not supported");
});

test("a refused fullscreen request keeps Expand and rejects nothing", async () => {
  const { doc } = await shownView({ errors: { "ui/request-display-mode": "Denied" } });
  const expand = all(doc.root).find(n => n.tag === "button" && text(n) === "Expand");
  await expand.click();
  assert.strictEqual(expand.hidden, false);
});

test("the loading skeleton gets the usable height before the link arrives", async () => {
  mock.timers.enable({ apis: ["setTimeout"] });
  const host = fakeHost({ context: { containerDimensions: { maxHeight: 600 } } });
  const doc = fakeDocument();
  createView(host.bridge, doc).start();
  await new Promise(resolve => setImmediate(resolve));
  assert.strictEqual(host.methods().includes("tools/call"), false);
  assert.strictEqual(doc.root.style.height, "600px");
  assert.deepStrictEqual(sizeReports(host), [{ width: 400, height: 600 }]);
  mock.timers.reset();
});

test("expand on a flexible-height host drops the inline height", async () => {
  const { host, doc } = await shownView({ context: { containerDimensions: { maxHeight: 600 } } });
  const expand = all(doc.root).find(n => n.tag === "button" && text(n) === "Expand");
  assert.strictEqual(doc.root.style.height, "600px");

  await expand.click();

  assert.strictEqual(doc.root.style.height, "");
  host.notify("ui/notifications/host-context-changed", { displayMode: "inline" });
  assert.strictEqual(doc.root.style.height, "600px");
  assert.deepStrictEqual(sizeReports(host).at(-1), { width: 400, height: 600 });
  assert.strictEqual(sizeReports(host).length, 2);
});

test("unsigned link shows the button even when the origin is allowed", async () => {
  assert.strictEqual(chooseMode({ url: `${dashboard}/x`, origin: dashboard, target: "dashboard", signedIn: false }, [dashboard]), "button");

  const { doc } = await shownView({ signedIn: false });
  assert.strictEqual(find(doc.root, "iframe"), undefined);
  assert.strictEqual(text(find(doc.root, "button")), "Open in Anythink");
});

test("open-in-new-tab that ui_open refuses shows the refusal and keeps the frame", async () => {
  const { host, doc, view } = await shownView({ failOpen: "That page isn't available.", failFrom: 2 });

  await view.frameMessage({ origin: dashboard, data: { type: "open-in-new-tab", path: "https://console.firebase.google.com/" } });

  assert.ok(find(doc.root, "iframe"));
  const notice = all(doc.root).find(n => n.attributes && n.attributes.class === "notice");
  assert.strictEqual(text(notice), "That page isn't available.");
  assert.strictEqual(notice.hidden, false);
  assert.ok(!host.methods().includes("ui/open-link"));
});

test("the loading state says what it's loading", () => {
  const html = require("node:fs").readFileSync(require.resolve("./view.html"), "utf8");
  assert.match(html, /<div id="root"><div class="panel skeleton" role="status"><p>Loading the dashboard…<\/p><\/div><\/div>/);
});

async function slowView(options, step = host => host.notify("ui/notifications/tool-input", { arguments: { entity: "orders", project: "p1" } })) {
  mock.timers.enable({ apis: ["setTimeout"] });
  const host = fakeHost(options);
  const doc = fakeDocument();
  createView(host.bridge, doc).start();
  await step(host);
  await new Promise(resolve => setImmediate(resolve));
  mock.timers.tick(9999);
  const before = text(doc.root);
  mock.timers.tick(1);
  mock.timers.reset();
  return { host, doc, before };
}

const slowNote = "The dashboard is taking too long to load here.";

test("a host that never sends the tool input gets the Open in Anythink button after 10 seconds", async () => {
  const { host, doc, before } = await slowView({}, () => {});
  assert.strictEqual(before, "");
  assert.match(text(doc.root), /Open in Anythink/);
  assert.match(text(doc.root), new RegExp(slowNote));

  await find(doc.root, "button").click();

  const call = host.sent.find(m => m.method === "tools/call");
  assert.deepStrictEqual(call.params, { name: "ui_open", arguments: { tool: "data_list" } });
  assert.strictEqual(host.methods().at(-1), "ui/open-link");
});

test("a host that never sends the tool result still shows the dashboard", async () => {
  const { doc } = await slowView();
  assert.ok(find(doc.root, "iframe"));
  assert.doesNotMatch(text(doc.root), new RegExp(slowNote));
});

test("a host that never answers ui_open gets the Open in Anythink button after 10 seconds", async () => {
  const { host, doc } = await slowView({ unanswered: ["tools/call"] });
  assert.ok(host.methods().includes("tools/call"));
  assert.strictEqual(find(doc.root, "iframe"), undefined);
  assert.match(text(doc.root), /Open in Anythink/);
  assert.match(text(doc.root), new RegExp(slowNote));
});

test("a slow host with no tool to link gets a plain message after 10 seconds", async () => {
  const { doc } = await slowView({ toolName: null });
  assert.strictEqual(find(doc.root, "button"), undefined);
  assert.strictEqual(text(doc.root).trim(), slowNote);
});

test("a tool result that arrives after the time limit still shows the dashboard", async () => {
  const { host, doc } = await slowView({ toolName: null });
  host.notify("ui/notifications/tool-result", { content: [], _meta: { "anythink/tool": "data_list" } });
  await new Promise(resolve => setImmediate(resolve));
  assert.ok(find(doc.root, "iframe"));
});

function fakeChannels() {
  const open = new Set();
  return class {
    constructor(name) { this.name = name; open.add(this); }
    postMessage(data) {
      const copy = structuredClone(data);
      for (const peer of open) if (peer !== this && peer.name === this.name) setImmediate(() => peer.onmessage?.({ data: copy }));
    }
  };
}

const settle = () => new Promise(resolve => setTimeout(resolve, 20));
const pastHandover = () => new Promise(resolve => setTimeout(resolve, 350));

function listener(Channel) {
  const peer = new Channel("anythink-window");
  peer.received = [];
  peer.onmessage = ({ data }) => peer.received.push(data);
  return peer;
}

async function pinged(Channel) {
  const peer = listener(Channel);
  peer.postMessage({ kind: "ping", from: "peer" });
  await settle();
  return peer;
}

async function loaded(doc) {
  find(doc.root, "iframe").listeners.load?.();
  await settle();
  return find(doc.root, "iframe").contentWindow.posted;
}

const plays = posted => posted.map(p => [p.message.type, p.message.tool ?? p.message.createdId ?? p.message.error]);
const navigate = (view, path) => view.frameMessage({ origin: dashboard, data: { type: "navigation", path } });
const withoutSender = ({ from, hidden, ...message }) => message;

test("ClaudeView_CallsUiOpenOnToolInput", async () => {
  for (const Channel of [undefined, fakeChannels()]) {
    const host = fakeHost();
    const doc = fakeDocument();
    createView(host.bridge, doc, Channel).start();
    host.notify("ui/notifications/tool-input", { arguments: { entity: "orders", project: "p1" } });
    await pastHandover();

    const open = host.sent.find(m => m.method === "tools/call");
    assert.deepStrictEqual(open?.params, { name: "ui_open", arguments: { tool: "data_list", arguments: { entity: "orders", project: "p1" } } });
    assert.ok(find(doc.root, "iframe"));
  }
});

test("ClaudeView_Window_PostsPlayIntoFrame", async () => {
  const { doc } = await shownView({ toolName: "data_create", toolResult: { content: [{ type: "text", text: "{}" }], _meta: { "anythink/created_id": "42" } } });
  assert.deepStrictEqual(find(doc.root, "iframe").contentWindow.posted, []);

  const posted = await loaded(doc);

  const callId = posted[0]?.message.callId;
  assert.ok(callId);
  assert.deepStrictEqual(posted, [
    { message: { type: "anythink-play", callId, tool: "data_create", input: { entity: "orders", project: "p1" } }, origin: dashboard },
    { message: { type: "anythink-saved", callId, createdId: "42" }, origin: dashboard },
  ]);
});

test("ClaudeView_Window_PostsFailedWhenTheCallFails", async () => {
  const { doc } = await shownView({ toolResult: { isError: true, content: [{ type: "text", text: "Entity orders not found." }] } });

  const posted = await loaded(doc);

  assert.deepStrictEqual(plays(posted), [["anythink-play", "data_list"], ["anythink-failed", "Entity orders not found."]]);
  assert.strictEqual(posted[1].message.callId, posted[0].message.callId);
  assert.strictEqual(posted[1].origin, dashboard);
});

test("ClaudeView_Window_PostsFailedWhenCancelled", async () => {
  const host = fakeHost();
  const doc = fakeDocument();
  const started = createView(host.bridge, doc).start();
  host.notify("ui/notifications/tool-input", { arguments: { entity: "orders", project: "p1" } });
  await settle();
  host.notify("ui/notifications/tool-cancelled", { reason: "user" });
  await started;

  const posted = await loaded(doc);

  assert.deepStrictEqual(plays(posted), [["anythink-play", "data_list"], ["anythink-failed", "The request was cancelled, so there's nothing to show."]]);
});

test("ClaudeView_NoWindowAnswers_BecomesTheWindow", async () => {
  const Channel = fakeChannels();
  const { doc, view } = await shownView({ Channel });
  await navigate(view, "/org/1/entities/orders");
  const peer = await pinged(Channel);

  assert.ok(find(doc.root, "iframe"));
  const pongs = peer.received.filter(m => m.kind === "pong" && m.to === "peer");
  assert.strictEqual(pongs.length, 1);
  assert.strictEqual(pongs[0].windowId, pongs[0].from);
  assert.strictEqual(pongs[0].path, "/org/1/entities/orders");
});

test("ClaudeView_HandsOverToTheOpenWindow", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  const peer = listener(Channel);
  const b = await shownView({ Channel, toolName: "data_create", toolResult: { content: [], _meta: { "anythink/created_id": "7" } } });
  await settle();

  assert.match(text(b.doc.root), /Shown in the Anythink window/);
  assert.strictEqual(find(b.doc.root, "iframe"), undefined);
  assert.ok(!b.host.methods().includes("tools/call"));
  assert.ok(!b.host.methods().includes("ui/open-link"));

  const windowId = peer.received.find(m => m.kind === "pong").windowId;
  const [play, result] = peer.received.filter(m => m.kind === "play" || m.kind === "result").map(withoutSender);
  assert.ok(play?.callId);
  assert.deepStrictEqual(play, { kind: "play", to: windowId, callId: play.callId, tool: "data_create", input: { entity: "orders", project: "p1" } });
  assert.deepStrictEqual(result, { kind: "result", to: windowId, callId: play.callId, ok: true, createdId: "7" });

  assert.strictEqual(find(a.doc.root, "iframe").attributes.src, transfer(1));
  const posted = await loaded(a.doc);
  assert.deepStrictEqual(plays(posted), [["anythink-play", "data_list"], ["anythink-saved", undefined], ["anythink-play", "data_create"], ["anythink-saved", "7"]]);
  assert.ok(posted.every(p => p.origin === dashboard));
  assert.strictEqual(posted[2].message.callId, play.callId);
});

test("ClaudeView_HandOver_FailedCallReachesTheWindow", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  await shownView({ Channel, toolResult: { isError: true, content: [{ type: "text", text: "Entity orders not found." }] } });
  await settle();

  const posted = await loaded(a.doc);

  assert.deepStrictEqual(plays(posted).slice(2), [["anythink-play", "data_list"], ["anythink-failed", "Entity orders not found."]]);
});

test("ClaudeView_HandOver_NoteIs48pxTall", async () => {
  const Channel = fakeChannels();
  await shownView({ Channel });
  const b = await shownView({ Channel, context: { containerDimensions: { height: 500, width: 400 } } });

  assert.strictEqual(b.doc.root.style.height, "48px");
  assert.deepStrictEqual(sizeReports(b.host).at(-1), { width: 400, height: 48 });
});

test("ClaudeView_InThePane_TakesOverAsTheWindow", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  await navigate(a.view, "/org/1/entities/orders");
  const b = await shownView({ Channel, context: { displayMode: "fullscreen" }, firstLink: 2 });
  const peer = await pinged(Channel);

  assert.strictEqual(b.host.sent.find(m => m.method === "tools/call").params.arguments.path, "/org/1/entities/orders");
  assert.ok(find(b.doc.root, "iframe"));
  assert.strictEqual(find(a.doc.root, "iframe"), undefined);
  assert.match(text(a.doc.root), /Shown in the Anythink window/);
  assert.deepStrictEqual(peer.received.filter(m => m.kind === "pong").map(m => m.to), ["peer"]);

  const c = await shownView({ Channel, toolName: "workflows_get" });
  await settle();
  assert.match(text(c.doc.root), /Shown in the Anythink window/);
  assert.ok(!c.host.methods().includes("tools/call"));
  assert.deepStrictEqual(plays(await loaded(b.doc)).filter(([type]) => type === "anythink-play"), [["anythink-play", "data_list"], ["anythink-play", "workflows_get"]]);
});

test("ClaudeView_InThePane_NoPathYet_OpensTheToolsPage", async () => {
  const Channel = fakeChannels();
  await shownView({ Channel });
  const b = await shownView({ Channel, context: { displayMode: "fullscreen" } });

  assert.deepStrictEqual(b.host.sent.find(m => m.method === "tools/call").params.arguments, { tool: "data_list", arguments: { entity: "orders", project: "p1" } });
});

test("ClaudeView_Teardown_StopsAnswering", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  a.host.notify("ui/resource-teardown", {});
  const b = await shownView({ Channel });

  assert.ok(find(b.doc.root, "iframe"));
});

test("ClaudeView_WindowSessionEnded_StopsAnswering", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  await a.view.frameMessage({ origin: dashboard, data: { type: "exit-management" } });
  const peer = await pinged(Channel);

  assert.ok(!peer.received.some(m => m.kind === "pong"));
  const b = await shownView({ Channel });
  assert.ok(find(b.doc.root, "iframe"));
});

test("ClaudeView_WindowInHiddenTab_DoesNotAnswer", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  a.doc.hidden = true;
  const peer = await pinged(Channel);

  assert.ok(!peer.received.some(m => m.kind === "pong"));
  const b = await shownView({ Channel });
  assert.ok(find(b.doc.root, "iframe"));
});

test("ClaudeView_MessagesAddressedToAnotherWindow_Ignored", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  const peer = listener(Channel);
  for (const kind of ["play", "result", "take"])
    peer.postMessage({ kind, to: "someone-else", from: "peer", callId: "stray", tool: "secrets_create", input: { value: "x" }, ok: true });
  await settle();

  const posted = await loaded(a.doc);
  assert.strictEqual(posted.length, 2);
  assert.ok(posted.every(p => p.message.callId === posted[0].message.callId && p.message.callId !== "stray"));
  assert.ok(find(a.doc.root, "iframe"));
  assert.ok(!peer.received.some(m => m.kind === "taken"));
});

test("ClaudeView_NoBroadcastChannel_OneWindowPerCall", async () => {
  const a = await shownView();
  const b = await shownView();

  assert.ok(find(a.doc.root, "iframe"));
  assert.ok(find(b.doc.root, "iframe"));
  assert.deepStrictEqual(plays(await loaded(a.doc))[0], ["anythink-play", "data_list"]);
  assert.deepStrictEqual(plays(await loaded(b.doc))[0], ["anythink-play", "data_list"]);
});

test("ClaudeView_ButtonMode_NeverPings", async () => {
  const Channel = fakeChannels();
  const peer = listener(Channel);
  const { doc } = await shownView({ Channel, frameDomains: [] });
  await settle();

  assert.ok(find(doc.root, "button"));
  assert.deepStrictEqual(peer.received, []);
});

test("ClaudeView_BackgroundTab_StillHandsOver", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel, hidden: true });
  const b = await shownView({ Channel, hidden: true, toolName: "workflows_get" });
  await settle();

  assert.match(text(b.doc.root), /Shown in the Anythink window/);
  assert.deepStrictEqual(plays(await loaded(a.doc))[2], ["anythink-play", "workflows_get"]);
});

test("ClaudeView_HandOver_WindowTakesTheNewCall", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  await shownView({ Channel, toolName: "dashboards_data", firstLink: 2 });
  await settle();
  await a.view.frameMessage({ origin: dashboard, data: { type: "open-in-new-tab", path: "/org/1/x" } });

  const open = a.host.sent.filter(m => m.method === "tools/call").at(-1);
  assert.strictEqual(open.params.arguments.tool, "dashboards_data");
  assert.strictEqual(open.params.arguments.path, "/org/1/x");
});

test("ClaudeView_ChannelUnavailable_OneWindowPerCall", async () => {
  const Channel = class { constructor() { throw new Error("SecurityError"); } };
  const { doc } = await shownView({ Channel });

  assert.ok(find(doc.root, "iframe"));
});

test("ClaudeView_Note_IsCentredInItsStrip", async () => {
  const Channel = fakeChannels();
  await shownView({ Channel });
  const b = await shownView({ Channel });
  const html = require("node:fs").readFileSync(require.resolve("./view.html"), "utf8");
  const rule = html.match(/\.panel\.note\{[^}]*\}/)[0];

  assert.strictEqual(b.doc.root.children[0].attributes.class, "panel note");
  assert.match(rule, /justify-content:center/);
  assert.match(rule, /padding:0 24px/);
});
