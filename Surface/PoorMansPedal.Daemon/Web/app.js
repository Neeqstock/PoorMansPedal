"use strict";

const form = document.querySelector("#controls-form");
const fieldset = document.querySelector("#controls-fieldset");
const mappings = document.querySelector("#mappings");
const preview = document.querySelector("#preview");
const status = document.querySelector("#save-status");
const deviceList = document.querySelector("#devices");
const vibration = document.querySelector("#vibration");
const vibrationStatus = document.querySelector("#vibration-status");
const ids = ["kick", "snare", "hat", "clap"];
const colors = ["orange", "blue", "yellow", "purple"];
let currentState;
let vibrationPending = false;

function showDevices(state) {
  if (typeof state.accessCode !== "string") throw new Error("Access code unavailable.");
  document.querySelector("#connection-text").textContent = "Server online";
  document.querySelector("#server-led").classList.remove("offline");
  document.querySelector("#device-count").textContent = String(state.sessions.length);
  document.querySelector("#access-code").textContent = state.accessCode || "Disabled";
  document.querySelector("#midi-backend").textContent = state.midi;
  if (!vibrationPending) {
    vibration.checked = state.vibrateWhilePressed;
    vibration.disabled = false;
  }
  deviceList.replaceChildren();
  if (!state.sessions.length) {
    const empty = document.createElement("p");
    empty.className = "empty";
    empty.textContent = "Waiting for phones…";
    deviceList.append(empty);
    return;
  }
  for (const session of state.sessions) {
    const row = document.createElement("div");
    row.className = "device-row";
    const icon = document.createElement("span");
    icon.className = "device-icon";
    icon.setAttribute("aria-hidden", "true");
    const name = document.createElement("strong");
    name.textContent = session.name;
    const transport = document.createElement("span");
    transport.className = "transport";
    transport.textContent = session.transport.toUpperCase();
    row.append(icon, name, transport);
    deviceList.append(row);
  }
}

function renderControls(state) {
  currentState = state;
  form.elements.layout.value = state.layout;
  document.querySelector("#custom-warning").hidden = !state.customScreen;
  document.querySelector("#touchpad-warning").hidden = !state.touchpadActive || state.customScreen;
  document.querySelector("#keyboard-backend").textContent = state.keyboard;
  mappings.replaceChildren();
  for (const [index, region] of state.regions.entries()) {
    const row = document.createElement("div");
    row.className = "mapping";
    row.dataset.index = index;
    const number = document.createElement("span");
    number.className = `mapping-number ${colors[index]}`;
    number.textContent = String(index + 1).padStart(2, "0");
    const fields = document.createElement("div");
    fields.className = "mapping-fields";
    function select(name, label, options, value, kind = "all") {
      const input = document.createElement("select");
      input.name = `${name}-${region.id}`;
      for (const [text, option] of options) input.add(new Option(text, option));
      input.value = value;
      addField(label, input, kind);
    }
    function text(name, label, value, kind, min, max) {
      const input = document.createElement("input");
      input.name = `${name}-${region.id}`;
      input.value = value;
      if (min !== undefined) {
        input.type = "number";
        input.min = String(min);
        input.max = String(max);
        input.step = "1";
      } else {
        input.maxLength = 100;
        input.placeholder = "e.g. Ctrl+K";
      }
      addField(label, input, kind);
    }
    function addField(label, input, kind) {
      const wrapper = document.createElement("label");
      wrapper.className = "mapping-field";
      wrapper.dataset.kind = kind;
      wrapper.textContent = label;
      input.setAttribute("aria-label", `Button ${index + 1}: ${label}`);
      wrapper.append(input);
      fields.append(wrapper);
    }
    select("type", "Action", [["Keyboard", "keyboard"], ["MIDI note", "midi"], ["MIDI CC", "midiCc"]], region.type);
    text("shortcut", "Shortcut", region.shortcut, "keyboard");
    select("mode", "Mode", [["Tap", "tap"], ["Hold", "hold"]], region.mode.toLowerCase(), "keyboard");
    text("channel", "Channel", region.channel, "midi-common", 1, 16);
    text("note", "Note", region.note, "midi", 0, 127);
    text("velocity", "Velocity", region.velocity, "midi", 1, 127);
    text("controller", "Controller", region.controller, "midiCc", 0, 127);
    const when = region.pressValue != null && region.releaseValue != null ? "both" :
      region.releaseValue != null ? "release" : region.pressValue != null ? "press" : "both";
    select("when", "Send on", [["Press", "press"], ["Release", "release"], ["Both", "both"]], when, "midiCc");
    text("press", "Press value", region.pressValue ?? 127, "press", 0, 127);
    text("release", "Release value", region.releaseValue ?? 0, "release", 0, 127);
    row.append(number, fields);
    mappings.append(row);
  }
  fieldset.disabled = state.customScreen;
  renderPreview();
}

function renderPreview() {
  if (!currentState) return;
  const layout = form.elements.layout.value;
  preview.className = `preview ${layout}`;
  preview.replaceChildren();
  for (const [index, id] of ids.entries()) {
    const visible = layout === "four" || index < 2;
    const row = mappings.querySelector(`[data-index="${index}"]`);
    row.hidden = !visible;
    const type = form.elements[`type-${id}`].value;
    const when = form.elements[`when-${id}`].value;
    for (const field of row.querySelectorAll(".mapping-field")) {
      const kind = field.dataset.kind;
      const active = kind === "all" || kind === type ||
        (kind === "midi-common" && type !== "keyboard") ||
        (kind === "press" && type === "midiCc" && when !== "release") ||
        (kind === "release" && type === "midiCc" && when !== "press");
      field.hidden = !active;
      const input = field.querySelector("input, select");
      input.disabled = !visible || !active;
      input.required = visible && active;
    }
    if (!visible) continue;
    const pad = document.createElement("div");
    pad.className = `preview-pad ${colors[index]}`;
    const label = document.createElement("strong");
    label.textContent = actionLabel(id);
    pad.append(label);
    preview.append(pad);
  }
}

function actionLabel(id) {
  const field = name => form.elements[`${name}-${id}`].value;
  if (field("type") === "keyboard") return field("shortcut").trim() || "—";
  if (field("type") === "midi") return `N${field("note")} V${field("velocity")} CH${field("channel")}`;
  const when = field("when");
  return `CC${field("controller")} ${when !== "release" ? `ON${field("press")} ` : ""}${when !== "press" ? `OFF${field("release")} ` : ""}CH${field("channel")}`;
}

async function loadState() {
  const response = await fetch("/api/state");
  if (!response.ok) throw new Error("Unable to read server state.");
  return response.json();
}

form.addEventListener("input", renderPreview);
form.addEventListener("change", renderPreview);
form.addEventListener("submit", async event => {
  event.preventDefault();
  const button = document.querySelector("#save-button");
  button.disabled = true;
  status.textContent = "Saving…";
  status.className = "";
  const payload = {
    layout: form.elements.layout.value,
    regions: ids.map(id => ({
      id,
      shortcut: form.elements[`shortcut-${id}`].value,
      mode: form.elements[`mode-${id}`].value,
      type: form.elements[`type-${id}`].value,
      channel: Number(form.elements[`channel-${id}`].value),
      note: Number(form.elements[`note-${id}`].value),
      velocity: Number(form.elements[`velocity-${id}`].value),
      controller: Number(form.elements[`controller-${id}`].value),
      pressValue: form.elements[`when-${id}`].value === "release" ? null : Number(form.elements[`press-${id}`].value),
      releaseValue: form.elements[`when-${id}`].value === "press" ? null : Number(form.elements[`release-${id}`].value),
    })),
  };
  try {
    const response = await fetch("/api/controls", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload),
    });
    const data = await response.json();
    if (!response.ok) throw new Error(data.error || data.detail || "Save failed.");
    renderControls(data);
    showDevices(data);
    status.textContent = "Saved and sent.";
    status.className = "success";
  } catch (error) {
    status.textContent = error.message;
    status.className = "error";
  } finally {
    button.disabled = false;
  }
});

vibration.addEventListener("change", async () => {
  const enabled = vibration.checked;
  vibrationPending = true;
  vibration.disabled = true;
  vibrationStatus.textContent = "Saving…";
  vibrationStatus.className = "";
  try {
    const response = await fetch("/api/vibration", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ enabled }),
    });
    const data = await response.json();
    if (!response.ok) throw new Error(data.error || data.detail || "Save failed.");
    vibration.checked = data.vibrateWhilePressed;
    vibrationStatus.textContent = "Saved.";
    vibrationStatus.className = "success";
  } catch (error) {
    vibration.checked = !enabled;
    vibrationStatus.textContent = error.message;
    vibrationStatus.className = "error";
  } finally {
    vibrationPending = false;
    vibration.disabled = false;
  }
});

loadState().then(state => {
  renderControls(state);
  showDevices(state);
}).catch(error => {
  status.textContent = error.message;
  status.className = "error";
});

setInterval(() => loadState().then(showDevices).catch(() => {
  document.querySelector("#connection-text").textContent = "Server unreachable";
  document.querySelector("#server-led").classList.add("offline");
  document.querySelector("#access-code").textContent = "—";
  if (!vibrationPending) vibration.disabled = true;
}), 3000);
