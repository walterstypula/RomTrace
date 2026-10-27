// Talking to SsmLogger, over a WebSocket. Messages come in as JSON, and go to the function
// given to connect(). Commands go out with send().

import { $ } from "./dom.js";

let socket = null;
let receive = null;      // what to do with each message; given to connect()
let quitting = false;    // the user clicked Quit, so a closed socket is expected

export function connect(onMessage) {
  receive = onMessage;
  openSocket();
}

function openSocket() {
  socket = new WebSocket(`ws://${location.host}/ws`);
  socket.onopen = () => { $("offline").hidden = true; };
  socket.onmessage = event => receive(JSON.parse(event.data));
  socket.onclose = () => {
    if (quitting) {
      $("offline").textContent = "SsmLogger has stopped. You can close this tab.";
      $("offline").hidden = false;
      return;
    }

    // SsmLogger stopped or restarted. Keep trying, so the page comes back by itself.
    $("offline").hidden = false;
    setTimeout(openSocket, 2000);
  };
}

// Sends a command, like send("connect", { cable: "COM3" }). While SsmLogger can't be reached,
// it's dropped: the offline banner is showing, and the page catches up when it's back.
export function send(type, fields = {}) {
  if (socket?.readyState === WebSocket.OPEN) {
    socket.send(JSON.stringify({ type, ...fields }));
  }
}

// Tells SsmLogger to stop. The socket then closes, and the page says so instead of reconnecting.
export function quit() {
  quitting = true;
  send("quit");
}
