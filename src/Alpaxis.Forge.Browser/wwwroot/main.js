import { dotnet } from './_framework/dotnet.js';

globalThis.forgeStoreGet = key => globalThis.localStorage.getItem('forge:' + key);
globalThis.forgeStoreSet = (key, value) => globalThis.localStorage.setItem('forge:' + key, value);
globalThis.forgeStoreRemove = key => globalThis.localStorage.removeItem('forge:' + key);
globalThis.forgeBase = () => document.baseURI;
globalThis.forgeSetTitle = title => { document.title = title; };

let audio = null;
globalThis.forgePlayWav = async (bytes, rate) => {
	audio ??= new (globalThis.AudioContext || globalThis.webkitAudioContext)();
	const copy = bytes.slice().buffer;
	const buffer = await audio.decodeAudioData(copy);
	const source = audio.createBufferSource();
	source.buffer = buffer;
	source.playbackRate.value = rate > 0 ? rate : 1;
	source.connect(audio.destination);
	source.start();
};

const runtime = await dotnet.withApplicationArgumentsFromQuery().create();
const config = runtime.getConfig();
await runtime.runMain(config.mainAssemblyName, [globalThis.location.search]);
