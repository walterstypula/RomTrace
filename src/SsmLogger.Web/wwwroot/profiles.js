// The Profile list, and the Save and Delete buttons next to it. A profile is a named set of
// ticks, kept by SsmLogger.

import { $ } from "./dom.js";
import { send } from "./connection.js";

let profiles = [];       // the saved profiles' names, from the last state
let lastUsed = null;     // the profile loaded or saved last, or null

// The Profile list. Its first choice isn't a profile: it says which profile was loaded or saved
// last, if any, and it's always the one shown. So picking any profile, even that same one
// again (after changing some ticks, say), is a change, and loads it.
export function renderProfiles(state, idle) {
  profiles = state.profiles;
  lastUsed = state.profile;

  const select = $("profile");
  const first = lastUsed === null ? "(pick one to load)" : `${lastUsed} (last used)`;
  const wanted = [new Option(first, "")];
  for (const name of profiles) {
    wanted.push(new Option(name, name));
  }

  // Only replace the options when they've changed, or the list would close while the user has it open.
  const oldTexts = [];
  for (const option of select.options) {
    oldTexts.push(option.text);
  }
  const newTexts = wanted.map(option => option.text);
  if (oldTexts.join("\n") !== newTexts.join("\n")) {
    select.replaceChildren(...wanted);
  }

  select.value = "";
  select.disabled = !idle;
  $("saveProfile").disabled = !idle;
  $("deleteProfile").disabled = !idle || lastUsed === null;
}

// The saved profile with this name, ignoring capitals (file names on Windows and macOS do too,
// so "track day" would replace "Track day"), or undefined if there isn't one.
function findProfile(name) {
  return profiles.find(saved => saved.toLowerCase() === name.toLowerCase());
}

export function setUpProfileButtons() {
  // Picking a profile loads it: its parameters get ticked. The profile itself doesn't change.
  $("profile").onchange = () => {
    const name = $("profile").value;
    $("profile").value = ""; // back to the first choice, so the same profile can be picked again
    if (name) send("loadProfile", { name });
  };

  $("saveProfile").onclick = () => {
    const typed = prompt("Save the ticked parameters to the profile called:", lastUsed ?? "");
    if (typed === null) return; // cancelled
    const name = typed.trim();
    const existing = findProfile(name);
    if (existing !== undefined && !confirm(`Replace the profile "${existing}" with what's ticked now?`)) return;
    send("saveProfile", { name });
  };

  $("deleteProfile").onclick = () => {
    if (lastUsed === null) return;
    if (!confirm(`Delete the profile "${lastUsed}"?`)) return;
    send("deleteProfile", { name: lastUsed });
  };
}
