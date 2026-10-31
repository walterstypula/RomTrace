// The settings dialog: where log files go, where to find logger.json, device plugins and the
// ECU definitions, fast polling, and which logged values say the ECU heard knock. SsmLogger
// saves them when the user clicks OK.

import { $ } from "./dom.js";
import { send } from "./connection.js";

export function openSettings(state) {
  const settings = state.settings;
  $("logFolder").value = settings.logFolder;
  fillFolderList($("definitionFolders"), settings.definitionFolders);
  fillFolderList($("pluginFolders"), settings.pluginFolders);
  $("romDefinitionFolder").value = settings.romDefinitionFolder;
  $("fastPolling").checked = settings.fastPolling;
  showKnockSettings(settings.knock);
  fillKnockPresets(state.knockPresets);
  $("settingsPath").textContent = state.settingsPath;
  // Closing with Esc leaves returnValue as it was, so clear the last "save" or it would save again.
  $("settingsDialog").returnValue = "";
  $("settingsDialog").showModal();
}

export function setUpSettingsDialog() {
  $("useKnockPreset").addEventListener("click", () => {
    showKnockSettings(knockPresets[$("knockPreset").selectedIndex].settings);
  });
  $("settingsDialog").addEventListener("close", () => {
    if ($("settingsDialog").returnValue !== "save") return;
    send("saveSettings", {
      settings: {
        logFolder: $("logFolder").value.trim(),
        definitionFolders: folderListValues($("definitionFolders")),
        pluginFolders: folderListValues($("pluginFolders")),
        romDefinitionFolder: $("romDefinitionFolder").value.trim(),
        fastPolling: $("fastPolling").checked,
        knock: {
          fallingValues: lines($("knockFalling")),
          risingValues: lines($("knockRising")),
          detailValues: lines($("knockDetails")),
        },
      },
    });
  });
}

// One text box per folder, with buttons to reorder and remove it, and one to add another.
function fillFolderList(container, folders) {
  container.replaceChildren();
  folders.forEach(folder => addFolderRow(container, folder));
  const add = makeButton("Add folder");
  add.onclick = () => addFolderRow(container, "").querySelector("input").focus();
  container.append(add);
}

function addFolderRow(container, folder) {
  const row = document.createElement("div");
  row.className = "folder";
  const input = document.createElement("input");
  input.type = "text";
  input.value = folder;
  const up = makeButton("↑");
  up.onclick = () => {
    const previous = row.previousElementSibling;
    if (previous) {
      previous.before(row);
    }
  };

  const down = makeButton("↓");
  down.onclick = () => {
    const next = row.nextElementSibling;
    // The last thing in the list is the "Add folder" button, which must stay last.
    if (next && next.classList.contains("folder")) {
      next.after(row);
    }
  };

  const remove = makeButton("Remove");
  remove.onclick = () => row.remove();

  row.append(input, up, down, remove);

  // New rows go just above the "Add folder" button (which isn't there yet while the list is first filled).
  const addButton = container.querySelector(":scope > button");
  if (addButton) {
    addButton.before(row);
  } else {
    container.append(row);
  }
  return row;
}

// type="button", so clicking it inside the settings form doesn't close the dialog.
function makeButton(text) {
  const button = document.createElement("button");
  button.type = "button";
  button.textContent = text;
  return button;
}

function folderListValues(container) {
  return [...container.querySelectorAll(".folder input")].map(input => input.value.trim()).filter(Boolean);
}

// ---- Knock ----

let knockPresets = [];   // { name, settings }: ready-made knock settings, like the Subaru ones

function fillKnockPresets(presets) {
  knockPresets = presets;
  $("knockPreset").replaceChildren(...presets.map(preset => new Option(preset.name)));
}

// One name per line in each box.
function showKnockSettings(knock) {
  $("knockFalling").value = knock.fallingValues.join("\n");
  $("knockRising").value = knock.risingValues.join("\n");
  $("knockDetails").value = knock.detailValues.join("\n");
}

// The box's lines, without blank ones or spaces at either end.
function lines(textarea) {
  return textarea.value.split("\n").map(line => line.trim()).filter(Boolean);
}
