const panel = document.querySelector('main');
const statusLabel = document.querySelector('#status');
const action = document.querySelector('#action');
const endpoint = document.querySelector('#endpoint');
const feedback = document.querySelector('#feedback');
const copy = document.querySelector('#copy');
const host = window.chrome?.webview;
let timer;

function render({ endpoint: address, error }) {
  clearTimeout(timer);
  panel.dataset.state = address ? 'running' : 'stopped';
  statusLabel.textContent = address ? 'Online' : 'Offline';
  action.querySelector('span').textContent = address ? 'Stop server' : error ? 'Retry' : 'Start server';
  endpoint.value = address || '';
  endpoint.placeholder = 'Available when online';
  copy.disabled = !address;
  action.disabled = false;
  feedback.textContent = error || '';
}

if (host) {
  document.querySelector('small').hidden = true;
  document.title = 'Revit MCP';
  action.disabled = copy.disabled = true;
  endpoint.value = '';
  host.addEventListener('message', event => render(event.data));
  host.postMessage('status');
} else {
  render({});
}

action.addEventListener('click', () => {
  if (action.disabled) return;
  const starting = panel.dataset.state === 'stopped';
  action.disabled = copy.disabled = true;
  feedback.textContent = '';
  panel.dataset.state = 'busy';
  statusLabel.textContent = starting ? 'Starting' : 'Stopping';
  action.querySelector('span').textContent = 'Please wait';
  if (host) host.postMessage(starting ? 'start' : 'stop');
  else setTimeout(() => render({ endpoint: starting ? 'http://localhost:5500/' : null }), 600);
});

copy.addEventListener('click', async () => {
  clearTimeout(timer);
  try {
    await navigator.clipboard.writeText(endpoint.value);
    feedback.textContent = 'Endpoint copied.';
  } catch {
    endpoint.select();
    feedback.textContent = 'Press Ctrl+C to copy the selected endpoint.';
  }
  timer = setTimeout(() => { feedback.textContent = ''; }, 2500);
});
