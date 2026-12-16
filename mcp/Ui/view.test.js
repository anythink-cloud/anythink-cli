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

function fakeHost({ frameDomains = [dashboard], displayModes = ["inline", "fullscreen"], toolName = "data_list", context = {}, failOpen, failFrom = 1, errors = {}, signedIn = true, unanswered = [], firstLink = 1, refusePath } = {}) {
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
      if (refusePath && msg.params.arguments.path) return { isError: true, content: [{ type: "text", text: "That page isn't available." }] };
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
  host.notify("ui/notifications/tool-input", options.input ?? { arguments: { entity: "orders", project: "p1" } });
  if (options.toolResult !== null) host.notify("ui/notifications/tool-result", options.toolResult || { content: [{ type: "text", text: "ok" }] });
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

test("navigation's path comes from its url, only when the url is on the framed origin", () => {
  const event = data => ({ origin: dashboard, data });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "navigation", url: `${dashboard}/org/42/entities/orders?x=1#top` }), dashboard), { type: "navigation", path: "/org/42/entities/orders?x=1#top" });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "navigation", url: "https://evil.example.com/org/42/x" }), dashboard), { type: "navigation" });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "navigation", url: 5 }), dashboard), { type: "navigation" });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "navigation", path: "/org/42/x" }), dashboard), { type: "navigation" });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "exit-management", url: `${dashboard}/org/42/x` }), dashboard), { type: "exit-management" });
});

test("navigation keeps a boolean dirty flag and nothing else", () => {
  const event = data => ({ origin: dashboard, data });
  const url = `${dashboard}/org/42/entities/orders`;
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "navigation", url, dirty: true }), dashboard), { type: "navigation", path: "/org/42/entities/orders", dirty: true });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "navigation", url: "x", dirty: false }), dashboard), { type: "navigation", dirty: false });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "navigation", url, dirty: "yes" }), dashboard), { type: "navigation", path: "/org/42/entities/orders" });
  assert.deepStrictEqual(acceptFrameMessage(event({ type: "exit-management", dirty: true }), dashboard), { type: "exit-management" });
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

test("expand sits in its own strip above the dashboard and covers none of it", async () => {
  const { doc } = await shownView();
  assert.deepStrictEqual(doc.root.children.map(n => n.tag), ["button", "iframe"]);

  const css = require("node:fs").readFileSync(require.resolve("./view.html"), "utf8");
  const rule = selector => css.split("\n").find(line => line.startsWith(`${selector}{`));
  assert.match(rule("#root"), /display:flex;flex-direction:column/);
  assert.match(rule("iframe"), /flex:1;min-height:0/);
  assert.doesNotMatch(rule(".expand"), /position|display/);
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
    static open = open;
    constructor(name) { this.name = name; open.add(this); }
    postMessage(data) {
      const copy = structuredClone(data);
      for (const peer of open) if (peer !== this && peer.name === this.name) setImmediate(() => peer.onmessage?.({ data: copy }));
    }
    close() { open.delete(this); }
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

const navigate = (view, path) => view.frameMessage({ origin: dashboard, data: { type: "navigation", url: dashboard + path } });
const frameOf = ({ doc }) => find(doc.root, "iframe");
const isHello = p => p.message.type === "anythink-hello";
const postedTo = shown => frameOf(shown).contentWindow.posted.filter(p => !isHello(p));
const hellos = shown => frameOf(shown).contentWindow.posted.filter(isHello);

async function loaded(shown, path = "/org/1/entities/orders") {
  frameOf(shown).listeners.load?.();
  await navigate(shown.view, path);
  await settle();
  return postedTo(shown);
}

async function waitingWindow(t) {
  t.mock.timers.enable({ apis: ["setInterval"] });
  const host = fakeHost();
  const doc = fakeDocument();
  const view = createView(host.bridge, doc);
  view.start();
  host.notify("ui/notifications/tool-input", { arguments: { entity: "orders", project: "p1" } });
  await settle();
  return { host, doc, view };
}

test("ClaudeView_FrameReadyBeforeLoad_HelloGetsTheQueuedPlayThrough", async t => {
  const shown = await waitingWindow(t);
  await navigate(shown.view, "/org/1/entities/orders");
  frameOf(shown).listeners.load();
  shown.host.notify("ui/notifications/tool-result", { content: [], _meta: { "anythink/created_id": "5" } });
  await settle();
  assert.deepStrictEqual(plays(postedTo(shown)), [["anythink-play", "data_list"]]);

  t.mock.timers.tick(300);
  assert.deepStrictEqual(hellos(shown), [{ message: { type: "anythink-hello" }, origin: dashboard }]);
  await navigate(shown.view, "/org/1/entities/orders");

  assert.deepStrictEqual(frameOf(shown).contentWindow.posted.map(p => p.message.type), ["anythink-play", "anythink-hello", "anythink-saved"]);
});

test("ClaudeView_NothingQueued_NeverSaysHello", async t => {
  const shown = await waitingWindow(t);
  await navigate(shown.view, "/org/1/entities/orders");
  frameOf(shown).listeners.load();
  t.mock.timers.tick(900);
  assert.strictEqual(hellos(shown).length, 0);

  shown.host.notify("ui/notifications/tool-result", { content: [] });
  await settle();
  t.mock.timers.tick(300);
  assert.strictEqual(hellos(shown).length, 1);
});

test("ClaudeView_Hello_StopsOnceReady", async t => {
  const shown = await waitingWindow(t);
  frameOf(shown).listeners.load();
  t.mock.timers.tick(600);
  assert.strictEqual(hellos(shown).length, 2);

  await navigate(shown.view, "/org/1/entities/orders");
  t.mock.timers.tick(900);

  assert.strictEqual(hellos(shown).length, 2);
  assert.deepStrictEqual(plays(postedTo(shown)), [["anythink-play", "data_list"]]);
});

test("ClaudeView_Hello_StopsOnTeardown", async t => {
  const shown = await waitingWindow(t);
  t.mock.timers.tick(300);
  assert.strictEqual(hellos(shown).length, 1);

  shown.host.notify("ui/resource-teardown", {});
  t.mock.timers.tick(900);

  assert.strictEqual(hellos(shown).length, 1);
});

test("ClaudeView_Hello_StopsWhenNoLongerTheWindow", async t => {
  const shown = await waitingWindow(t);
  const frame = frameOf(shown);
  t.mock.timers.tick(300);
  assert.strictEqual(frame.contentWindow.posted.filter(isHello).length, 1);

  await shown.view.frameMessage({ origin: dashboard, data: { type: "exit-management" } });
  t.mock.timers.tick(900);

  assert.strictEqual(frame.contentWindow.posted.filter(isHello).length, 1);
});

const plays = posted => posted.map(p => [p.message.type, p.message.tool ?? p.message.createdId ?? p.message.error]);
const withoutSender = ({ from, hidden, ...message }) => message;
const opens = host => host.sent.filter(m => m.method === "tools/call").map(m => m.params.arguments);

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
  const shown = await shownView({ toolName: "data_create", toolResult: { content: [{ type: "text", text: "{}" }], _meta: { "anythink/created_id": "42" } } });
  assert.deepStrictEqual(postedTo(shown), []);

  const posted = await loaded(shown);

  const callId = posted[0]?.message.callId;
  assert.ok(callId);
  assert.deepStrictEqual(posted, [
    { message: { type: "anythink-play", callId, tool: "data_create", input: { entity: "orders", project: "p1" } }, origin: dashboard },
    { message: { type: "anythink-saved", callId, createdId: "42" }, origin: dashboard },
  ]);
});

test("ClaudeView_Window_PlaysOnlyOnceBreezeSaysItIsReady", async () => {
  const Channel = fakeChannels();
  const shown = await shownView({ Channel });
  const frame = frameOf(shown);
  const windowId = (await pinged(Channel)).received.find(m => m.kind === "pong").from;

  frame.listeners.load();
  await settle();
  assert.deepStrictEqual(frame.contentWindow.posted.filter(p => !isHello(p)), []);

  await shown.view.frameMessage({ origin: dashboard, data: { type: "navigation", url: "not a url" } });
  assert.deepStrictEqual(plays(frame.contentWindow.posted.filter(p => !isHello(p))), [["anythink-play", "data_list"], ["anythink-saved", undefined]]);

  frame.listeners.load();
  const peer = listener(Channel);
  peer.postMessage({ kind: "play", to: windowId, from: "peer", callId: "c2", tool: "workflows_get", input: {} });
  peer.postMessage({ kind: "result", to: windowId, from: "peer", callId: "c2", ok: true });
  await settle();
  assert.strictEqual(frame.contentWindow.posted.filter(p => !isHello(p)).length, 2);

  await navigate(shown.view, "/org/1/workflows/5");
  assert.deepStrictEqual(plays(frame.contentWindow.posted.filter(p => !isHello(p))).slice(2), [["anythink-play", "workflows_get"], ["anythink-saved", undefined]]);
});

test("ClaudeView_Window_PostsFailedWhenTheCallFails", async () => {
  const shown = await shownView({ toolResult: { isError: true, content: [{ type: "text", text: "Entity orders not found." }] } });

  const posted = await loaded(shown);

  assert.deepStrictEqual(plays(posted), [["anythink-play", "data_list"], ["anythink-failed", "Entity orders not found."]]);
  assert.strictEqual(posted[1].message.callId, posted[0].message.callId);
  assert.strictEqual(posted[1].origin, dashboard);
});

test("ClaudeView_Window_PostsFailedWhenCancelled", async () => {
  const host = fakeHost();
  const doc = fakeDocument();
  const view = createView(host.bridge, doc);
  const started = view.start();
  host.notify("ui/notifications/tool-input", { arguments: { entity: "orders", project: "p1" } });
  await settle();
  host.notify("ui/notifications/tool-cancelled", { reason: "user" });
  await started;

  const posted = await loaded({ doc, view });

  assert.deepStrictEqual(plays(posted), [["anythink-play", "data_list"], ["anythink-failed", "The request was cancelled, so there's nothing to show."]]);
});

test("ClaudeView_Play_AlwaysCarriesAnInputObject", async () => {
  const shown = await shownView({ toolName: "users_me", input: {} });

  assert.deepStrictEqual((await loaded(shown))[0].message.input, {});
});

test("ClaudeView_Window_CredentialToolsPlayWithoutInput", async () => {
  for (const tool of ["integrations_connect", "integrations_oauth_configure", "integrations_execute"]) {
    const args = { integration: "stripe", api_key: "sk_test_x", project: "p1" };
    const shown = await shownView({ toolName: tool, input: { arguments: args } });

    const [first] = await loaded(shown);
    assert.deepStrictEqual(first.message, { type: "anythink-play", callId: first.message.callId, tool, input: {} });
    assert.deepStrictEqual(opens(shown.host)[0], { tool, arguments: args });
  }
});

test("ClaudeView_HandOver_CredentialToolSendsNoInput", async () => {
  const Channel = fakeChannels();
  await shownView({ Channel });
  const peer = listener(Channel);
  await shownView({ Channel, toolName: "integrations_oauth_configure", input: { arguments: { client_secret: "s", project: "p1" } } });
  await settle();

  const play = peer.received.find(m => m.kind === "play");
  assert.strictEqual(play?.tool, "integrations_oauth_configure");
  assert.deepStrictEqual(play.input, {});
});

test("ClaudeView_NoWindowAnswers_BecomesTheWindow", async () => {
  const Channel = fakeChannels();
  const { doc, view } = await shownView({ Channel });
  await navigate(view, "/org/42/entities/orders?x=1");
  const peer = await pinged(Channel);

  assert.ok(find(doc.root, "iframe"));
  const pongs = peer.received.filter(m => m.kind === "pong" && m.to === "peer");
  assert.strictEqual(pongs.length, 1);
  assert.strictEqual(pongs[0].windowId, undefined);
  assert.strictEqual(pongs[0].dirty, false);
  assert.strictEqual(pongs[0].path, "/org/42/entities/orders?x=1");
  assert.strictEqual(pongs[0].project, "p1");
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

  const windowId = peer.received.find(m => m.kind === "pong").from;
  const [play, result] = peer.received.filter(m => m.kind === "play" || m.kind === "result").map(withoutSender);
  assert.ok(play?.callId);
  assert.deepStrictEqual(play, { kind: "play", to: windowId, callId: play.callId, tool: "data_create", input: { entity: "orders", project: "p1" } });
  assert.deepStrictEqual(result, { kind: "result", to: windowId, callId: play.callId, ok: true, createdId: "7" });

  assert.strictEqual(frameOf(a).attributes.src, transfer(1));
  const posted = await loaded(a);
  assert.deepStrictEqual(plays(posted), [["anythink-play", "data_list"], ["anythink-saved", undefined], ["anythink-play", "data_create"], ["anythink-saved", "7"]]);
  assert.ok(posted.every(p => p.origin === dashboard));
  assert.strictEqual(posted[2].message.callId, play.callId);
});

test("ClaudeView_OtherProject_OpensItsOwnWindow", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  const b = await shownView({ Channel, input: { arguments: { entity: "orders", project: "p2" } } });
  const c = await shownView({ Channel, input: { arguments: { entity: "orders" } } });
  await settle();

  for (const other of [b, c]) {
    assert.ok(frameOf(other));
    assert.strictEqual(opens(other.host).length, 1);
    assert.strictEqual(opens(other.host)[0].path, undefined);
  }
  assert.ok(frameOf(a));
  assert.deepStrictEqual(plays(await loaded(a)), [["anythink-play", "data_list"], ["anythink-saved", undefined]]);
});

test("ClaudeView_DefaultProject_HandsOverToADefaultProjectWindow", async () => {
  const Channel = fakeChannels();
  await shownView({ Channel, input: { arguments: { entity: "orders" } } });
  const b = await shownView({ Channel, input: { arguments: { entity: "customers" } } });

  assert.match(text(b.doc.root), /Shown in the Anythink window/);
  assert.ok(!b.host.methods().includes("tools/call"));
});

test("ClaudeView_HandOver_FailedCallReachesTheWindow", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  await shownView({ Channel, toolResult: { isError: true, content: [{ type: "text", text: "Entity orders not found." }] } });
  await settle();

  const posted = await loaded(a);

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
  await navigate(a.view, "/org/42/entities/orders?x=1");
  const b = await shownView({ Channel, context: { displayMode: "fullscreen" }, firstLink: 2 });
  await settle();
  const peer = await pinged(Channel);

  assert.deepStrictEqual(opens(b.host), [{ tool: "data_list", arguments: { entity: "orders", project: "p1" }, path: "/org/42/entities/orders?x=1" }]);
  assert.ok(frameOf(b));
  assert.strictEqual(frameOf(a), undefined);
  assert.match(text(a.doc.root), /Shown in the Anythink window/);
  assert.deepStrictEqual(peer.received.filter(m => m.kind === "pong").map(m => m.to), ["peer"]);

  const c = await shownView({ Channel, toolName: "workflows_get" });
  await settle();
  assert.match(text(c.doc.root), /Shown in the Anythink window/);
  assert.ok(!c.host.methods().includes("tools/call"));
  assert.deepStrictEqual(plays(await loaded(b)).filter(([type]) => type === "anythink-play"), [["anythink-play", "data_list"], ["anythink-play", "workflows_get"]]);
});

test("ClaudeView_InThePane_RefusedPath_RetriesWithoutIt", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  await navigate(a.view, "/org/42/entities/orders");
  const b = await shownView({ Channel, context: { displayMode: "fullscreen" }, refusePath: true });
  await settle();

  assert.deepStrictEqual(opens(b.host).map(o => o.path), ["/org/42/entities/orders", undefined]);
  assert.ok(frameOf(b));
  assert.strictEqual(frameOf(a), undefined);
});

test("ClaudeView_InThePane_CantFrame_LeavesTheWindowAlone", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  const peer = listener(Channel);
  const b = await shownView({ Channel, context: { displayMode: "fullscreen" }, signedIn: false });
  await settle();

  assert.ok(find(b.doc.root, "button"));
  assert.ok(frameOf(a));
  assert.ok(!peer.received.some(m => m.kind === "take"));
  const again = await pinged(Channel);
  assert.strictEqual(again.received.filter(m => m.kind === "pong").length, 1);
});

test("ClaudeView_InThePane_NoPathYet_OpensTheToolsPage", async () => {
  const Channel = fakeChannels();
  await shownView({ Channel });
  const b = await shownView({ Channel, context: { displayMode: "fullscreen" } });

  assert.deepStrictEqual(opens(b.host), [{ tool: "data_list", arguments: { entity: "orders", project: "p1" } }]);
});

test("ClaudeView_NoteMovedIntoThePane_TakesOver", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  await navigate(a.view, "/org/42/entities/orders");
  const b = await shownView({ Channel, toolName: "workflows_get", toolResult: null, firstLink: 2 });
  await settle();
  assert.match(text(b.doc.root), /Shown in the Anythink window/);

  b.host.notify("ui/notifications/host-context-changed", { displayMode: "fullscreen" });
  await settle();

  assert.deepStrictEqual(opens(b.host).map(o => o.path), ["/org/42/entities/orders"]);
  assert.ok(frameOf(b));
  assert.strictEqual(frameOf(a), undefined);
  assert.deepStrictEqual(plays(await loaded(b)), [["anythink-play", "workflows_get"]]);
  b.host.notify("ui/notifications/tool-result", { content: [] });
  await settle();
  assert.deepStrictEqual(plays(postedTo(b)), [["anythink-play", "workflows_get"], ["anythink-saved", undefined]]);
});

test("ClaudeView_EndedCall_TakesOverWithoutReplay", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  await navigate(a.view, "/org/42/entities/orders");
  const b = await shownView({ Channel, toolName: "workflows_get", firstLink: 2 });
  await settle();

  b.host.notify("ui/notifications/host-context-changed", { displayMode: "fullscreen" });
  await settle();

  assert.deepStrictEqual(opens(b.host).map(o => o.path), ["/org/42/entities/orders"]);
  assert.ok(frameOf(b));
  assert.deepStrictEqual(await loaded(b), []);
});

test("ClaudeView_InThePane_DirtyWindow_IsNotTaken", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  await a.view.frameMessage({ origin: dashboard, data: { type: "navigation", url: `${dashboard}/org/42/entities/orders`, dirty: true } });
  const peer = listener(Channel);
  const b = await shownView({ Channel, toolName: "data_create", context: { displayMode: "fullscreen" } });
  await settle();

  assert.match(text(b.doc.root), /Shown in the Anythink window/);
  assert.ok(!b.host.methods().includes("tools/call"));
  assert.ok(frameOf(a));
  assert.ok(!peer.received.some(m => m.kind === "take"));
  assert.deepStrictEqual(plays(await loaded(a)).slice(2), [["anythink-play", "data_create"], ["anythink-saved", undefined]]);
});

test("ClaudeView_NoteMovedIntoThePane_DirtyWindow_StaysANote", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  const b = await shownView({ Channel, toolName: "data_create", toolResult: null });
  await a.view.frameMessage({ origin: dashboard, data: { type: "navigation", url: `${dashboard}/org/42/entities/orders`, dirty: true } });

  b.host.notify("ui/notifications/host-context-changed", { displayMode: "fullscreen" });
  await settle();

  assert.match(text(b.doc.root), /Shown in the Anythink window/);
  assert.ok(!b.host.methods().includes("tools/call"));
  assert.ok(frameOf(a));
  assert.strictEqual(plays(await loaded(a)).filter(([, tool]) => tool === "data_create").length, 1);
});

test("ClaudeView_TwoProjectWindows_HandsOverToTheMatchingOne", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  const b = await shownView({ Channel, input: { arguments: { entity: "orders", project: "p2" } } });
  const c = await shownView({ Channel, toolName: "data_create", input: { arguments: { entity: "orders", project: "p2" } } });
  await settle();

  assert.match(text(c.doc.root), /Shown in the Anythink window/);
  assert.ok(!c.host.methods().includes("tools/call"));
  assert.deepStrictEqual(plays(await loaded(b)).map(([, tool]) => tool).filter(Boolean), ["data_list", "data_create"]);
  assert.ok(!plays(await loaded(a)).some(([, tool]) => tool === "data_create"));
});

test("ClaudeView_InThePane_CantFrame_StillRelaysToTheWindow", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  const b = await shownView({ Channel, toolName: "data_create", context: { displayMode: "fullscreen" }, signedIn: false, toolResult: { content: [], _meta: { "anythink/created_id": "3" } } });
  await settle();

  assert.ok(find(b.doc.root, "button"));
  assert.ok(frameOf(a));
  assert.deepStrictEqual(plays(await loaded(a)).slice(2), [["anythink-play", "data_create"], ["anythink-saved", "3"]]);
});

test("ClaudeView_FrameNeverReady_GivesUpAfterTenSeconds", async t => {
  const shown = await waitingWindow(t);
  const frame = frameOf(shown);
  t.mock.timers.tick(9900);
  assert.ok(frameOf(shown));

  t.mock.timers.tick(600);

  assert.strictEqual(frameOf(shown), undefined);
  assert.match(text(shown.doc.root), /The dashboard is taking too long to load here\./);
  assert.ok(find(shown.doc.root, "button"));
  const said = frame.contentWindow.posted.filter(isHello).length;
  t.mock.timers.tick(3000);
  assert.strictEqual(frame.contentWindow.posted.filter(isHello).length, said);
});

test("ClaudeView_Play_InputOver16KB_IsDropped", async () => {
  const big = await shownView({ toolName: "data_create", input: { arguments: { entity: "orders", data: { text: "x".repeat(17 * 1024) } } } });
  const small = await shownView({ toolName: "data_create", input: { arguments: { entity: "orders", data: { text: "x".repeat(15 * 1024) } } } });

  assert.deepStrictEqual((await loaded(big))[0].message.input, {});
  assert.strictEqual(opens(big.host)[0].arguments.data.text.length, 17 * 1024);
  assert.strictEqual((await loaded(small))[0].message.input.data.text.length, 15 * 1024);
});

test("ClaudeView_TakenWindow_ForwardsLaterResults", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  const peer = await pinged(Channel);
  const windowId = peer.received.find(m => m.kind === "pong").from;
  peer.postMessage({ kind: "play", to: windowId, from: "x", callId: "x1", tool: "data_create", input: {} });
  const b = await shownView({ Channel, context: { displayMode: "fullscreen" } });
  await settle();
  assert.strictEqual(frameOf(a), undefined);

  peer.postMessage({ kind: "result", to: windowId, from: "x", callId: "x1", ok: true, createdId: "9" });
  await settle();

  const posted = await loaded(b);
  assert.deepStrictEqual(posted.filter(p => p.message.callId === "x1").map(p => p.message), [{ type: "anythink-saved", callId: "x1", createdId: "9" }]);
});

test("ClaudeView_Teardown_StopsAnswering", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  a.host.notify("ui/resource-teardown", {});
  const b = await shownView({ Channel });

  assert.ok(find(b.doc.root, "iframe"));
});

test("ClaudeView_Teardown_ClosesTheChannel", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  const before = Channel.open.size;

  a.host.notify("ui/resource-teardown", {});

  assert.strictEqual(Channel.open.size, before - 1);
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

  const posted = await loaded(a);
  assert.strictEqual(posted.length, 2);
  assert.ok(posted.every(p => p.message.callId === posted[0].message.callId && p.message.callId !== "stray"));
  assert.ok(frameOf(a));
});

test("ClaudeView_NoBroadcastChannel_OneWindowPerCall", async () => {
  const a = await shownView();
  const b = await shownView();

  assert.ok(frameOf(a));
  assert.ok(frameOf(b));
  assert.deepStrictEqual(plays(await loaded(a))[0], ["anythink-play", "data_list"]);
  assert.deepStrictEqual(plays(await loaded(b))[0], ["anythink-play", "data_list"]);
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
  assert.deepStrictEqual(plays(await loaded(a))[2], ["anythink-play", "workflows_get"]);
});

test("ClaudeView_HandOver_WindowKeepsItsOwnCallForNewTabs", async () => {
  const Channel = fakeChannels();
  const a = await shownView({ Channel });
  await shownView({ Channel, toolName: "integrations_connect", firstLink: 2 });
  await settle();
  await a.view.frameMessage({ origin: dashboard, data: { type: "open-in-new-tab", path: "/org/1/x" } });

  assert.deepStrictEqual(opens(a.host).at(-1), { tool: "data_list", arguments: { entity: "orders", project: "p1" }, path: "/org/1/x" });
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
