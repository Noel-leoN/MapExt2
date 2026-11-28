import React, { useState } from "react";
import classNames from "classnames";
import { useValue } from "cs2/api";
import { radio } from "cs2/bindings";
import { useLocalization } from "cs2/l10n";
import { FloatingButton, Tooltip } from "cs2/ui";
import { SIMPLE_RADIO_NETWORK } from "../bindings";
import { SimpleRadioPlaylist } from "./SimpleRadioPlaylist";
import styles from "./SimpleRadioPlaylist.module.scss";

const DEFAULT_ICON_URL = "coui://simpleradio/Resources/DefaultIcon.svg";

/**
 * 独立兜底面板按钮（挂载到 GameTopLeft）。
 * 仅在未来游戏版本更新导致 moduleRegistry.extend(StationDetail) 失败时激活。
 */
export const FallbackPlaylistButton: React.FC = () => {
    const [open, setOpen] = useState(false);
    const selectedNetwork = useValue(radio.selectedNetwork$);
    const { translate } = useLocalization();

    const tooltip = translate("SimpleRadio.UI.FallbackButtonTooltip", "SimpleRadio Playlist") ?? "SimpleRadio Playlist";
    const closeLabel = translate("SimpleRadio.UI.Close", "Close") ?? "Close";
    const notCustomHint =
        translate(
            "SimpleRadio.UI.FallbackNotCustomStation",
            "Select a SimpleRadio custom station in the radio panel to view its playlist."
        ) ?? "Select a SimpleRadio custom station in the radio panel to view its playlist.";

    return (
        <>
            <Tooltip tooltip={tooltip}>
                <FloatingButton
                    src={DEFAULT_ICON_URL}
                    selected={open}
                    onClick={() => setOpen((prev) => !prev)}
                />
            </Tooltip>

            {open && (
                <div className={styles.fallbackAnchor}>
                    {selectedNetwork === SIMPLE_RADIO_NETWORK ? (
                        <SimpleRadioPlaylist isFallback onClose={() => setOpen(false)} />
                    ) : (
                        <div className={classNames(styles.root, styles.fallbackRoot)}>
                            <div className={styles.header}>
                                <div className={styles.headerTop}>
                                    <span className={styles.stationName}>{tooltip}</span>
                                    <Tooltip tooltip={closeLabel}>
                                        <button
                                            type="button"
                                            className={styles.closeButton}
                                            onClick={() => setOpen(false)}
                                        >
                                            X
                                        </button>
                                    </Tooltip>
                                </div>
                            </div>
                            <div className={styles.emptyState}>{notCustomHint}</div>
                        </div>
                    )}
                </div>
            )}
        </>
    );
};
