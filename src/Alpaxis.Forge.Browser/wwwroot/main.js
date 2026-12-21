import { dotnet } from './_framework/dotnet.js';

globalThis.forgeStoreGet = key => globalThis.localStorage.getItem('forge:' + key);
globalThis.forgeStoreSet = (key, value) => globalThis.localStorage.setItem('forge:' + key, value);
globalThis.forgeStoreRemove = key => globalThis.localStorage.removeItem('forge:' + key);
globalThis.forgeBase = () => document.baseURI;
globalThis.forgeSetTitle = title => { document.title = title; };

let folder = [];
let batch = [];
globalThis.forgePickFolder = extensions => new Promise(resolve => {
	const input = document.createElement('input');
	input.type = 'file';
	input.webkitdirectory = true;
	input.style.display = 'none';
	const finish = count => { input.remove(); resolve(count); };
	input.addEventListener('cancel', () => finish(-1));
	input.addEventListener('change', () => {
		const wanted = extensions.split(' ');
		folder = Array.from(input.files).filter(file => wanted.some(extension => file.name.toLowerCase().endsWith(extension)));
		finish(folder.length);
	});
	document.body.append(input);
	input.click();
});
globalThis.forgeFolderName = index => folder[index].webkitRelativePath || folder[index].name;
globalThis.forgeFolderRead = async (start, count) => {
	batch = await Promise.all(folder.slice(start, start + count).map(file => file.arrayBuffer().catch(() => new ArrayBuffer(0))));
};
globalThis.forgeFolderTake = index => new Uint8Array(batch[index]);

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
