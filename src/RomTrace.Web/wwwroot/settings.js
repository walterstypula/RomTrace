// The settings dialog, in five sections: the colour theme, logging, which logged values say the
// ECU heard knock, the folders RomTrace finds things in, and ROM editing. RomTrace saves them when
// the user clicks OK.

import { $ } from "./dom.js";
import { send } from "./connection.js";

let themeWhenOpened = "";   // to go back to, if the settings are cancelled after trying other themes

// Uses the saved theme. While the dialog is open, the page shows the one being tried instead.
export function showTheme(state) {
  if ($("settingsDialog").open) return;
  document.documentElement.dataset.theme = state.settings.theme;
}

export function openSettings(state) {
  const settings = state.settings;
  themeWhenOpened = settings.theme;
  showSettingsPage("settingsLook");
  $("theme").value = settings.theme;
  if ($("theme").selectedIndex < 0) $("theme").value = "amber"; // a name from a hand edit that isn't a theme
  $("logFolder").value = settings.logFolder;
  fillFolderList($("definitionFolders"), settings.definitionFolders);
  fillFolderList($("pluginFolders"), settings.pluginFolders);
  $("romDefinitionFolder").value = settings.romDefinitionFolder;
  $("fastPolling").checked = settings.fastPolling;
  $("ignoreDefinitionLimits").checked = settings.ignoreDefinitionLimits;
  fillKnockPresets(state.knockPresets);
  showKnockSettings(settings.knock);
  showWhichKnockPreset(settings.knock);
  $("settingsPath").textContent = state.settingsPath;
  // Closing with Esc leaves returnValue as it was, so clear the last "save" or it would save again.
  $("settingsDialog").returnValue = "";
  $("settingsDialog").showModal();
}

export function setUpSettingsDialog() {
  for (const button of $("settingsNav").querySelectorAll("button")) {
    button.addEventListener("click", () => showSettingsPage(button.getAttribute("aria-controls")));
  }
  // A box that has to be filled in can only say so while it's showing, so go to its section.
  $("settingsOk").addEventListener("click", () => {
    const blank = $("settingsDialog").querySelector("input:invalid");
    if (blank) showSettingsPage(blank.closest(".settings-page").id);
  });
  for (const button of document.querySelectorAll("[data-folder-for]")) {
    const input = $(button.dataset.folderFor);
    button.addEventListener("click", () => pickFolder(input.value.trim(), folder => { input.value = folder; }));
  }
  $("knockPreset").addEventListener("change", useKnockPreset);
  // Changing a name means these are no longer the ready-made set.
  $("knockOwn").addEventListener("input", () => {
    $("knockPreset").selectedIndex = knockPresets.length;
    ownKnockValues = knockValuesInBoxes();
  });
  // Picking a theme shows it straight away, so it can be tried before clicking OK.
  $("theme").addEventListener("change", () => {
    document.documentElement.dataset.theme = $("theme").value;
  });
  $("settingsDialog").addEventListener("close", () => {
    if ($("settingsDialog").returnValue !== "save") {
      document.documentElement.dataset.theme = themeWhenOpened;
      return;
    }
    send("saveSettings", {
      settings: {
        theme: $("theme").value,
        logFolder: $("logFolder").value.trim(),
        definitionFolders: folderListValues($("definitionFolders")),
        pluginFolders: folderListValues($("pluginFolders")),
        romDefinitionFolder: $("romDefinitionFolder").value.trim(),
        fastPolling: $("fastPolling").checked,
        ignoreDefinitionLimits: $("ignoreDefinitionLimits").checked,
        knock: knockValuesInBoxes(),
      },
    });
  });
}

// Shows one section of the dialog, by the id of its page.
function showSettingsPage(pageId) {
  for (const button of $("settingsNav").querySelectorAll("button")) {
    const page = button.getAttribute("aria-controls");
    button.setAttribute("aria-selected", page === pageId);
    $(page).hidden = page !== pageId;
  }
}

// ---- Folders ----

let canPickFolders = false;   // RomTrace can show the computer's own window for picking a folder
let folderBeingPicked = null; // { pickId, use } while this page waits for the window, or null

// Where RomTrace can't show the window, the Browse buttons go, and folders are typed in.
export function setCanPickFolders(canPick) {
  canPickFolders = canPick;
  $("settingsDialog").classList.toggle("can-browse", canPick);
}

// Asks RomTrace for the computer's own window. use is called with the folder, if one is picked.
function pickFolder(startFolder, use) {
  if (folderBeingPicked !== null) return; // the window is already open
  // A number that's different every time, so that this page knows its own answer when it comes.
  const pickId = String(Math.random());
  if (send("rom.pickFolder", { pickId, folder: startFolder })) {
    folderBeingPicked = { pickId, use };
  }
}

// From RomTrace: { type: "folderPicked", pickId, folder }. folder is null if the user cancelled.
// Every open page hears this, so it's only for this page if the pickId is the one it's waiting for.
export function folderPicked(message) {
  if (folderBeingPicked === null || folderBeingPicked.pickId !== message.pickId) return;
  const use = folderBeingPicked.use;
  folderBeingPicked = null;
  if (message.folder !== null) use(message.folder);
}

// With RomTrace out of touch, the answer will never come, so stop waiting for it.
export function stopWaitingForFolder() {
  folderBeingPicked = null;
}

// One row per folder, and a button to add another.
function fillFolderList(container, folders) {
  container.replaceChildren();
  folders.forEach(folder => addFolderRow(container, folder));
  const add = makeButton("Add folder...");
  add.onclick = () => addFolder(container);
  container.append(add);
}

// An empty row first, so that cancelling the window leaves somewhere to type a folder that can't
// be picked, like one starting with ~. A row left empty isn't saved.
function addFolder(container) {
  const input = addFolderRow(container, "").querySelector("input");
  input.focus();
  if (canPickFolders) {
    pickFolder("", folder => { input.value = folder; });
  }
}

// A folder's text box, with buttons to change it, move it and remove it.
function addFolderRow(container, folder) {
  const row = document.createElement("div");
  row.className = "folder";
  const input = document.createElement("input");
  input.type = "text";
  input.value = folder;
  input.setAttribute("aria-label", "Folder");

  const browse = makeButton("Browse...");
  browse.classList.add("browse");
  browse.onclick = () => pickFolder(input.value.trim(), picked => { input.value = picked; });

  const up = makeButton("↑", "Look here sooner");
  up.classList.add("move");
  up.onclick = () => {
    const previous = row.previousElementSibling;
    if (previous) {
      previous.before(row);
    }
  };

  const down = makeButton("↓", "Look here later");
  down.classList.add("move");
  down.onclick = () => {
    const next = row.nextElementSibling;
    // The last thing in the list is the "Add folder" button, which must stay last.
    if (next && next.classList.contains("folder")) {
      next.after(row);
    }
  };

  const remove = makeButton("✕", "Remove this folder");
  remove.onclick = () => row.remove();

  row.append(input, browse, up, down, remove);

  // New rows go just above the "Add folder" button (which isn't there yet while the list is first filled).
  const addButton = container.querySelector(":scope > button");
  if (addButton) {
    addButton.before(row);
  } else {
    container.append(row);
  }
  return row;
}

// type="button", so clicking it inside the settings form doesn't close the dialog. A button with
// only a symbol on it has a label, to say what it does.
function makeButton(text, label) {
  const button = document.createElement("button");
  button.type = "button";
  button.textContent = text;
  if (label) {
    button.title = label;
    button.setAttribute("aria-label", label);
  }
  return button;
}

function folderListValues(container) {
  return [...container.querySelectorAll(".folder input")].map(input => input.value.trim()).filter(Boolean);
}

// ---- Knock ----

let knockPresets = [];      // { name, settings }: ready-made knock settings, like the Subaru ones
let ownKnockValues = null;  // the user's own values, to go back to after trying a ready-made set

// The ready-made sets, then one more choice after them for the user's own values.
function fillKnockPresets(presets) {
  knockPresets = presets;
  const options = presets.map(preset => new Option(preset.name));
  options.push(new Option("My own values"));
  $("knockPreset").replaceChildren(...options);
}

// Picks the ready-made set these values are, or "My own values", with the boxes open to see them.
function showWhichKnockPreset(knock) {
  const wanted = JSON.stringify(knock);
  const match = knockPresets.findIndex(preset => JSON.stringify(preset.settings) === wanted);
  const isOwn = match < 0;
  $("knockPreset").selectedIndex = isOwn ? knockPresets.length : match;
  $("knockOwn").open = isOwn;
  ownKnockValues = isOwn ? knock : null;
}

function useKnockPreset() {
  const preset = knockPresets[$("knockPreset").selectedIndex];
  if (preset) {
    showKnockSettings(preset.settings);
    return;
  }

  // "My own values". With none yet, the set that's showing is a place to start from.
  if (ownKnockValues !== null) showKnockSettings(ownKnockValues);
  $("knockOwn").open = true;
}

// One name per line in each box.
function showKnockSettings(knock) {
  $("knockFalling").value = knock.fallingValues.join("\n");
  $("knockRising").value = knock.risingValues.join("\n");
  $("knockDetails").value = knock.detailValues.join("\n");
}

function knockValuesInBoxes() {
  return {
    fallingValues: lines($("knockFalling")),
    risingValues: lines($("knockRising")),
    detailValues: lines($("knockDetails")),
  };
}

// The box's lines, without blank ones or spaces at either end.
function lines(textarea) {
  return textarea.value.split("\n").map(line => line.trim()).filter(Boolean);
}
