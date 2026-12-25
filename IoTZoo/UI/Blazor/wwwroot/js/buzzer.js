const buzzers = new WeakMap();

export function initialize(svg, enableAudioOnInteraction = false) {
    const button = svg.parentElement.querySelector('.buzzer-enable-audio');
    const status = svg.parentElement.querySelector('.buzzer-audio-status');
    const scope = enableAudioOnInteraction ? svg.closest('[data-buzzer-audio-activation]') : null;
    if (enableAudioOnInteraction && !scope) throw new Error('Buzzer audio activation scope is missing.');
    const state = { waves: svg.querySelector('.buzzer-waves'), audio: null, audioEnabled: false, autoPending: enableAudioOnInteraction, queue: Promise.resolve(), disposed: false, timer: null, resolveDelay: null, oscillator: null, button, status, scope, onInteraction: null, onToggleAudio: null };
    buzzers.set(svg, state);
    const activate = async () => {
        state.autoPending = false;
        button.disabled = true;
        try {
            await enableAudio(svg);
            if (state.disposed) return;
            state.audioEnabled = true;
            button.textContent = 'Disable audio';
            status.textContent = 'Audio enabled.';
        } catch (error) {
            if (state.disposed) return;
            console.error('Could not enable virtual buzzer audio:', error);
            button.textContent = 'Enable audio';
            status.textContent = 'Audio could not be enabled. Check browser permissions and try again.';
        } finally {
            if (!state.disposed) button.disabled = false;
        }
    };
    state.onToggleAudio = () => {
        if (state.audioEnabled || state.autoPending) {
            state.autoPending = false;
            state.audioEnabled = false;
            stopOscillator(state);
            button.textContent = 'Enable audio';
            status.textContent = 'Audio disabled.';
        } else {
            void activate();
        }
    };
    state.onInteraction = event => {
        if (state.autoPending && event.target !== button && !button.contains(event.target)) void activate();
    };
    if (scope) {
        scope.addEventListener('click', state.onInteraction, true);
        button.textContent = 'Disable audio';
        status.textContent = 'Audio will start when you interact with the game.';
    }
    button.addEventListener('click', state.onToggleAudio);
    button.disabled = false;
}

export async function enableAudio(svg) {
    const state = buzzers.get(svg);
    if (!state || state.disposed) throw new Error('Buzzer is not initialized.');
    const AudioContext = window.AudioContext || window.webkitAudioContext;
    if (!AudioContext) throw new Error('Web Audio is not supported.');
    state.audio ||= new AudioContext();
    await state.audio.resume();
    if (state.audio.state !== 'running') throw new Error('Browser blocked audio playback.');
}

function stopOscillator(state) {
    if (state.oscillator) {
        state.oscillator.stop();
        state.oscillator.disconnect();
        state.oscillator = null;
    }
}

export function play(svg, notes) {
    const state = buzzers.get(svg);
    if (!state || state.disposed) throw new Error('Buzzer is not initialized.');
    state.queue = state.queue.then(async () => {
        for (const note of notes) {
            if (state.disposed) return;
            const sounding = note.frequencyHz > 0 && note.durationMs > 0;
            state.waves.setAttribute('opacity', sounding ? '1' : '0');
            if (sounding && state.audioEnabled && state.audio?.state === 'running') {
                const oscillator = state.audio.createOscillator();
                const gain = state.audio.createGain();
                oscillator.type = 'square';
                oscillator.frequency.value = note.frequencyHz;
                gain.gain.value = 0.08;
                oscillator.connect(gain);
                gain.connect(state.audio.destination);
                oscillator.start();
                state.oscillator = oscillator;
            }
            await new Promise(resolve => {
                state.resolveDelay = resolve;
                state.timer = setTimeout(resolve, note.durationMs);
            });
            state.timer = null;
            state.resolveDelay = null;
            stopOscillator(state);
        }
        state.waves.setAttribute('opacity', '0');
    }).catch(error => {
        state.waves.setAttribute('opacity', '0');
        state.status.textContent = 'Buzzer playback failed. Check the browser console for details.';
        console.error('Virtual buzzer playback failed:', error);
    });
}

export async function dispose(svg) {
    const state = buzzers.get(svg);
    if (!state) return;
    state.disposed = true;
    if (state.timer !== null) clearTimeout(state.timer);
    if (state.resolveDelay) state.resolveDelay();
    await state.queue;
    state.waves.setAttribute('opacity', '0');
    state.button.removeEventListener('click', state.onToggleAudio);
    if (state.scope) state.scope.removeEventListener('click', state.onInteraction, true);
    if (state.audio) await state.audio.close();
    buzzers.delete(svg);
}
