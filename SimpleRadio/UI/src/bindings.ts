import { bindValue, trigger } from "cs2/api";

export const SIMPLE_RADIO_GROUP = "simpleRadio";
export const SIMPLE_RADIO_NETWORK = "SimpleRadio_CustomNetwork";

export const PLAY_MODE_SHUFFLE = 0;
export const PLAY_MODE_SEQUENTIAL = 1;

export interface SongItem {
    title: string;
    artist: string;
    durationMs: number;
}

export const songs$ = bindValue<SongItem[]>(SIMPLE_RADIO_GROUP, "songs", []);
export const nowPlaying$ = bindValue<number>(SIMPLE_RADIO_GROUP, "nowPlaying", -1);
export const playMode$ = bindValue<number>(SIMPLE_RADIO_GROUP, "playMode", PLAY_MODE_SHUFFLE);

export function playSong(index: number): void {
    trigger(SIMPLE_RADIO_GROUP, "playSong", index);
}

export function setPlayMode(mode: number): void {
    trigger(SIMPLE_RADIO_GROUP, "setPlayMode", mode);
}
