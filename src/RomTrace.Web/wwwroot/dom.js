// A short way to find an element of index.html by its id, used all over the page.
export const $ = id => document.getElementById(id);

// An element with a class, and with text in it if there's any. className is "" for no class.
export function makeElement(tag, className, text = "") {
  const element = document.createElement(tag);
  if (className) element.className = className;
  element.textContent = text;
  return element;
}

// type="button", so clicking it inside a form doesn't send the form. A button with only a symbol
// on it has a label, to say what it does. text is "" when the caller fills the button in itself.
export function makeButton(text, label) {
  const button = document.createElement("button");
  button.type = "button";
  button.textContent = text;
  if (label) {
    button.title = label;
    button.setAttribute("aria-label", label);
  }
  return button;
}

export function svgElement(name, attributes = {}) {
  const element = document.createElementNS("http://www.w3.org/2000/svg", name);
  for (const [attribute, value] of Object.entries(attributes)) {
    element.setAttribute(attribute, value);
  }
  return element;
}

export function svgText(text, attributes) {
  const element = svgElement("text", attributes);
  element.textContent = text;
  return element;
}

// Only when it differs, or a screen reader could say it again each time the page is drawn.
export function setText(element, text) {
  if (element.textContent !== text) element.textContent = text;
}

// Fills a list with one item for each text.
export function fillList(list, texts) {
  list.replaceChildren(...texts.map(text => makeElement("li", "", text)));
}

// Only replaces the options when they've changed, or the list would close while the user has it open.
export function replaceOptions(select, wanted) {
  const oldTexts = [...select.options].map(option => option.text);
  const newTexts = wanted.map(option => option.text);
  if (oldTexts.join("\n") !== newTexts.join("\n")) {
    select.replaceChildren(...wanted);
  }
}
