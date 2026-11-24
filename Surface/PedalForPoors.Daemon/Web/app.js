"use strict";

const form = document.querySelector("#controls-form");
const fieldset = document.querySelector("#controls-fieldset");
const mappings = document.querySelector("#mappings");
const preview = document.querySelector("#preview");
const status = document.querySelector("#save-status");
const deviceList = document.querySelector("#devices");
const ids = ["kick", "snare", "hat", "clap"];
const colors = ["orange", "blue", "yellow", "purple"];
let currentState;

function showDevices(state) {
  if (typeof state.accessCode !== "string") throw new Error("Codice di accesso non disponibile.");
  document.querySelector("#connection-text").textContent = "Server attivo";
  document.querySelector("#server-led").classList.remove("offline");
  document.querySelector("#device-count").textContent = String(state.sessions.length);
  document.querySelector("#access-code").textContent = state.accessCode || "Disattivato";
  deviceList.replaceChildren();
  if (!state.sessions.length) {
    const empty = document.createElement("p");
    empty.className = "empty";
    empty.textContent = "In attesa di telefoni…";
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
  document.querySelector("#keyboard-backend").textContent = state.keyboard;
  mappings.replaceChildren();
  for (const [index, region] of state.regions.entries()) {
    const row = document.createElement("div");
    row.className = "mapping";
    row.dataset.index = index;
    const number = document.createElement("span");
    number.className = `mapping-number ${colors[index]}`;
    number.textContent = String(index + 1).padStart(2, "0");
    const label = document.createElement("label");
    label.textContent = `Tasto ${index + 1}`;
    const input = document.createElement("input");
    input.name = `shortcut-${region.id}`;
    input.value = region.shortcut;
    input.required = true;
    input.maxLength = 100;
    input.placeholder = "es. Ctrl+K";
    label.append(input);
    const modeLabel = document.createElement("label");
    modeLabel.textContent = "Modalità";
    const select = document.createElement("select");
    select.name = `mode-${region.id}`;
    select.add(new Option("Tocco", "tap"));
    select.add(new Option("Mantieni", "hold"));
    select.value = region.mode.toLowerCase();
    modeLabel.append(select);
    row.append(number, label, modeLabel);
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
    // Hidden shortcuts remain enabled and are saved with the profile.
    const input = form.elements[`shortcut-${id}`];
    input.required = visible;
    if (!visible) continue;
    const pad = document.createElement("div");
    pad.className = `preview-pad ${colors[index]}`;
    const shortcut = document.createElement("strong");
    shortcut.textContent = input.value.trim() || "—";
    pad.append(shortcut);
    preview.append(pad);
  }
}

async function loadState() {
  const response = await fetch("/api/state");
  if (!response.ok) throw new Error("Impossibile leggere lo stato del server.");
  return response.json();
}

form.addEventListener("input", renderPreview);
form.addEventListener("change", renderPreview);
form.addEventListener("submit", async event => {
  event.preventDefault();
  const button = document.querySelector("#save-button");
  button.disabled = true;
  status.textContent = "Salvataggio…";
  status.className = "";
  const payload = {
    layout: form.elements.layout.value,
    regions: ids.map(id => ({
      id,
      shortcut: form.elements[`shortcut-${id}`].value,
      mode: form.elements[`mode-${id}`].value,
    })),
  };
  try {
    const response = await fetch("/api/controls", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload),
    });
    const data = await response.json();
    if (!response.ok) throw new Error(data.error || data.detail || "Salvataggio non riuscito.");
    renderControls(data);
    showDevices(data);
    status.textContent = "Salvato e inviato.";
    status.className = "success";
  } catch (error) {
    status.textContent = error.message;
    status.className = "error";
  } finally {
    button.disabled = false;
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
  document.querySelector("#connection-text").textContent = "Server non raggiungibile";
  document.querySelector("#server-led").classList.add("offline");
  document.querySelector("#access-code").textContent = "—";
}), 3000);
