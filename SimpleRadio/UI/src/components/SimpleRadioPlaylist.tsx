import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import classNames from "classnames";
import { useValue } from "cs2/api";
import { radio } from "cs2/bindings";
import { useLocalization } from "cs2/l10n";
import { ScrollController, ScrollControllerCallback, Scrollable, Tooltip } from "cs2/ui";
import {
    PLAY_MODE_SEQUENTIAL,
    PLAY_MODE_SHUFFLE,
    nowPlaying$,
    playMode$,
    playSong,
    setPlayMode,
    songs$,
} from "../bindings";
import { getStationDetailClasses } from "../vanillaModules";
import styles from "./SimpleRadioPlaylist.module.scss";

// 曲目超过阈值时分页展示，避免首屏挂载过多 Cohtml DOM 节点造成卡顿
const PAGE_THRESHOLD = 200;
const PAGE_SIZE = 100;

/**
 * 本地滚动控制器（兜底）：仅在运行时拿不到 cs2/ui 导出的 ScrollController 时使用，
 * 按其声明的 _attachCallback/_detachCallback 约定对接 <Scrollable controller={...} />。
 */
class LocalScrollController {
    private _callback: ScrollControllerCallback | null = null;

    get container(): HTMLDivElement | null | undefined {
        return this._callback?.container;
    }

    scrollTo(x: number, y: number): void {
        this._callback?.scrollTo(x, y);
    }

    scrollBy(x: number, y: number): void {
        this._callback?.scrollBy(x, y);
    }

    smoothScrollTo(x: number, y: number): void {
        this._callback?.smoothScrollTo(x, y);
    }

    scrollIntoView(element: Element): void {
        this._callback?.scrollIntoView(element as never);
    }

    _attachCallback(callback: ScrollControllerCallback): void {
        if (this._callback == null) {
            this._callback = callback;
        }
    }

    _detachCallback(callback: ScrollControllerCallback): void {
        if (this._callback === callback) {
            this._callback = null;
        }
    }
}

/**
 * 优先使用 cs2/ui 导出的原版 ScrollController，与 Scrollable 的内部对接约定始终一致；
 * 运行时缺少该导出或构造失败时退回本地实现，避免歌单面板因此报错。
 */
function createScrollController(): ScrollController {
    if (typeof ScrollController === "function") {
        try {
            return new ScrollController();
        } catch (err) {
            console.warn("[SimpleRadio] Failed to create vanilla ScrollController, using local fallback:", err);
        }
    }
    return new LocalScrollController() as unknown as ScrollController;
}

export interface SimpleRadioPlaylistProps {
    className?: string;
    isFallback?: boolean;
    onClose?: () => void;
}

function formatDuration(durationMs: number): string {
    if (!durationMs || durationMs <= 0) {
        return "";
    }
    const totalSeconds = Math.round(durationMs / 1000);
    const hours = Math.floor(totalSeconds / 3600);
    const minutes = Math.floor((totalSeconds % 3600) / 60);
    const seconds = totalSeconds % 60;
    const secStr = seconds < 10 ? `0${seconds}` : `${seconds}`;
    if (hours > 0) {
        const minStr = minutes < 10 ? `0${minutes}` : `${minutes}`;
        return `${hours}:${minStr}:${secStr}`;
    }
    return `${minutes}:${secStr}`;
}

function formatTemplate(template: string, ...args: (string | number)[]): string {
    let result = template;
    for (let i = 0; i < args.length; i++) {
        result = result.replace(`{${i}}`, String(args[i]));
    }
    return result;
}

export const SimpleRadioPlaylist: React.FC<SimpleRadioPlaylistProps> = ({
    className,
    isFallback = false,
    onClose,
}) => {
    const songs = useValue(songs$);
    const nowPlaying = useValue(nowPlaying$);
    const playMode = useValue(playMode$);
    const selectedStation = useValue(radio.selectedStation$);
    const paused = useValue(radio.paused$);
    const { translate } = useLocalization();

    const [page, setPage] = useState(0);
    const [scrollToken, setScrollToken] = useState(0);

    const scrollController = useMemo(() => createScrollController(), []);
    const activeRowRef = useRef<HTMLButtonElement | null>(null);
    // 记录最近一次跨页/换台是否需要等待 Cohtml 完成多帧 Layout 重排
    const waitLayoutFramesRef = useRef<number>(2);
    const pageRef = useRef<number>(0);
    // 滚动在后续几帧里执行，读最新的当前曲与页起点
    const nowPlayingRef = useRef<number>(-1);
    const pageStartRef = useRef<number>(0);

    const t = useCallback(
        (key: string, fallback: string) => translate(key, fallback) ?? fallback,
        [translate]
    );

    const totalCount = songs ? songs.length : 0;
    const usePagination = totalCount > PAGE_THRESHOLD;
    const totalPages = usePagination ? Math.ceil(totalCount / PAGE_SIZE) : 1;
    const safePage = Math.min(page, Math.max(0, totalPages - 1));
    const pageStart = usePagination ? safePage * PAGE_SIZE : 0;
    pageRef.current = safePage;
    nowPlayingRef.current = nowPlaying;
    pageStartRef.current = pageStart;

    // 换台时回到第 1 页，等新列表排完版再滚动
    useEffect(() => {
        setPage(0);
        waitLayoutFramesRef.current = 2;
    }, [selectedStation]);

    // 翻到当前曲所在页并请求滚动过去（切歌自动跟随与 ◎ 按钮共用）
    const locateCurrent = useCallback(() => {
        if (nowPlaying < 0 || totalCount === 0) {
            return;
        }
        if (usePagination) {
            const targetPage = Math.floor(nowPlaying / PAGE_SIZE);
            if (targetPage >= 0 && targetPage < totalPages) {
                if (targetPage !== pageRef.current) {
                    waitLayoutFramesRef.current = 2;
                }
                setPage(targetPage);
            }
        }
        setScrollToken((token) => token + 1);
    }, [nowPlaying, totalCount, usePagination, totalPages]);

    // 首次打开、换台、切歌与刷新歌单时都自动定位；正翻在别的页查看时切歌，也会跳回当前曲
    useEffect(() => {
        locateCurrent();
    }, [locateCurrent, selectedStation, songs]);

    // 只在 scrollToken 变化（自动定位或点击 ◎）时滚动，玩家手动翻页不会被拉回；当前曲与页起点从 ref 读取。
    // 等待 Cohtml 完成新页/新电台列表的 Layout 重算（且避开原版 updateThumbs 的 2-rAF 刷新）后再滚动
    useEffect(() => {
        if (scrollToken === 0 || nowPlayingRef.current < 0) {
            return;
        }

        const minFrames = waitLayoutFramesRef.current;
        waitLayoutFramesRef.current = 1;
        const maxAttempts = 10;
        let cancelled = false;
        let rafId = 0;

        const tryScroll = (attempt: number) => {
            if (cancelled) {
                return;
            }

            if (attempt < minFrames) {
                rafId = requestAnimationFrame(() => tryScroll(attempt + 1));
                return;
            }

            const row = activeRowRef.current;
            const container = scrollController.container;
            if (!row || !container) {
                if (attempt < maxAttempts) {
                    rafId = requestAnimationFrame(() => tryScroll(attempt + 1));
                }
                return;
            }

            const rowRect = row.getBoundingClientRect();
            const containerRect = container.getBoundingClientRect();
            const layoutReady =
                rowRect.height > 0 &&
                containerRect.height > 0 &&
                container.scrollHeight > 0;

            if (!layoutReady) {
                if (attempt < maxAttempts) {
                    rafId = requestAnimationFrame(() => tryScroll(attempt + 1));
                }
                return;
            }

            // 目标行不是本页首行但相对容器仍在顶部原点，说明列表刚替换尚未排完，多等 1 帧
            const offsetInPage = nowPlayingRef.current - pageStartRef.current;
            if (
                offsetInPage > 0 &&
                Math.abs(rowRect.top - containerRect.top) < 1 &&
                container.scrollTop === 0 &&
                attempt < maxAttempts
            ) {
                rafId = requestAnimationFrame(() => tryScroll(attempt + 1));
                return;
            }

            // cs2/ui 声明的 Element 是 Cohtml 扩展版，与 DOM 的 HTMLButtonElement 类型不兼容，运行时是同一个元素
            scrollController.scrollIntoView(row as never);
        };

        rafId = requestAnimationFrame(() => tryScroll(0));

        return () => {
            cancelled = true;
            cancelAnimationFrame(rafId);
        };
    }, [scrollToken, scrollController]);

    const visibleSongs = useMemo(() => {
        if (!songs || songs.length === 0) {
            return [];
        }
        if (!usePagination) {
            return songs;
        }
        return songs.slice(pageStart, pageStart + PAGE_SIZE);
    }, [songs, usePagination, pageStart]);

    const handleSongClick = useCallback(
        (songIndex: number) => {
            playSong(songIndex);
            if (paused) {
                radio.setPaused(false);
            }
        },
        [paused]
    );

    const handleModeClick = useCallback(
        (mode: number) => {
            if (playMode !== mode) {
                setPlayMode(mode);
            }
        },
        [playMode]
    );

    const stationDetailClasses = isFallback ? {} : getStationDetailClasses();
    const rootClassName = isFallback
        ? classNames(styles.root, styles.fallbackRoot, className)
        : classNames(stationDetailClasses.stationDetail, styles.root, className);

    const countText = formatTemplate(t("SimpleRadio.UI.SongCount", "{0} tracks"), totalCount);
    const stationTitle = selectedStation || t("SimpleRadio.UI.PlaylistTitle", "Playlist");
    const modeTooltip = t(
        "SimpleRadio.UI.ModeTooltip",
        "Switch global playback order (synced with mod settings)"
    );
    const locateTooltip = t("SimpleRadio.UI.LocateCurrent", "Locate current track");
    const canLocate = nowPlaying >= 0 && totalCount > 0;

    return (
        <div className={rootClassName}>
            <div className={styles.header}>
                <div className={styles.stationTitleWrap}>
                    <span className={styles.stationName}>{stationTitle}</span>
                    <span className={styles.countBadge}>{countText}</span>
                </div>

                <div className={styles.headerControls}>
                    <Tooltip tooltip={locateTooltip}>
                        <button
                            type="button"
                            className={classNames(
                                styles.locateButton,
                                !canLocate && styles.locateButtonDisabled
                            )}
                            disabled={!canLocate}
                            onClick={locateCurrent}
                        >
                            ◎
                        </button>
                    </Tooltip>

                    <Tooltip tooltip={modeTooltip}>
                        <div className={styles.modeGroup}>
                            <button
                                type="button"
                                className={classNames(
                                    styles.modeButton,
                                    playMode === PLAY_MODE_SHUFFLE && styles.modeButtonActive
                                )}
                                onClick={() => handleModeClick(PLAY_MODE_SHUFFLE)}
                            >
                                {t("SimpleRadio.UI.ModeShuffle", "Shuffle")}
                            </button>
                            <button
                                type="button"
                                className={classNames(
                                    styles.modeButton,
                                    playMode === PLAY_MODE_SEQUENTIAL && styles.modeButtonActive
                                )}
                                onClick={() => handleModeClick(PLAY_MODE_SEQUENTIAL)}
                            >
                                {t("SimpleRadio.UI.ModeSequential", "Sequential")}
                            </button>
                        </div>
                    </Tooltip>

                    {isFallback && onClose && (
                        <Tooltip tooltip={t("SimpleRadio.UI.Close", "Close")}>
                            <button
                                type="button"
                                className={styles.closeButton}
                                onClick={onClose}
                            >
                                X
                            </button>
                        </Tooltip>
                    )}
                </div>
            </div>

            <div className={styles.listContainer}>
                {visibleSongs.length === 0 ? (
                    <div className={styles.emptyState}>
                        {t("SimpleRadio.UI.EmptyPlaylist", "No tracks in this station")}
                    </div>
                ) : (
                    <Scrollable
                        vertical
                        smooth
                        trackVisibility="scrollable"
                        controller={scrollController}
                        className={styles.scrollable}
                    >
                        <div className={styles.listInner}>
                            {visibleSongs.map((item, offset) => {
                                const songIndex = pageStart + offset;
                                const isActive = songIndex === nowPlaying;
                                const durationText = formatDuration(item.durationMs);
                                return (
                                    <button
                                        key={songIndex}
                                        ref={isActive ? activeRowRef : undefined}
                                        type="button"
                                        className={classNames(
                                            styles.songRow,
                                            isActive && styles.songRowActive
                                        )}
                                        onClick={() => handleSongClick(songIndex)}
                                    >
                                        <span
                                            className={classNames(
                                                styles.songIndex,
                                                isActive && styles.songIndexActive
                                            )}
                                        >
                                            {isActive ? "▶" : songIndex + 1}
                                        </span>
                                        <span className={styles.songText}>
                                            <span
                                                className={classNames(
                                                    styles.songTitle,
                                                    isActive && styles.songTitleActive
                                                )}
                                            >
                                                {item.title}
                                            </span>
                                            {item.artist && (
                                                <span className={styles.songArtist}>
                                                    {" - "}
                                                    {item.artist}
                                                </span>
                                            )}
                                        </span>
                                        {durationText && (
                                            <span className={styles.songDuration}>
                                                {durationText}
                                            </span>
                                        )}
                                    </button>
                                );
                            })}
                        </div>
                    </Scrollable>
                )}
            </div>

            {usePagination && (
                <div className={styles.pagination}>
                    <button
                        type="button"
                        className={classNames(
                            styles.pageButton,
                            safePage <= 0 && styles.pageButtonDisabled
                        )}
                        disabled={safePage <= 0}
                        onClick={() => setPage((p) => Math.max(0, p - 1))}
                    >
                        {t("SimpleRadio.UI.PrevPage", "Prev")}
                    </button>
                    <span className={styles.pageInfo}>
                        {formatTemplate(
                            t("SimpleRadio.UI.PageInfo", "Page {0} / {1}"),
                            safePage + 1,
                            totalPages
                        )}
                    </span>
                    <button
                        type="button"
                        className={classNames(
                            styles.pageButton,
                            safePage >= totalPages - 1 && styles.pageButtonDisabled
                        )}
                        disabled={safePage >= totalPages - 1}
                        onClick={() => setPage((p) => Math.min(totalPages - 1, p + 1))}
                    >
                        {t("SimpleRadio.UI.NextPage", "Next")}
                    </button>
                </div>
            )}
        </div>
    );
};
