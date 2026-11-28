import { ModRegistrar } from "cs2/modding";
import { FallbackPlaylistButton } from "components/FallbackPlaylistButton";
import { PlaylistDetailWrapper } from "components/PlaylistDetailWrapper";
import { STATION_DETAIL_EXPORT, STATION_DETAIL_MODULE } from "vanillaModules";

const register: ModRegistrar = (moduleRegistry) => {
    // 外层 try/catch 隔离异常，防止阻断后续其他 Mod 的 registrar
    try {
        try {
            moduleRegistry.extend(
                STATION_DETAIL_MODULE,
                STATION_DETAIL_EXPORT,
                PlaylistDetailWrapper
            );
        } catch (extendErr) {
            console.warn(
                "[SimpleRadio] Failed to extend vanilla StationDetail, falling back to GameTopLeft panel:",
                extendErr
            );
            moduleRegistry.append("GameTopLeft", FallbackPlaylistButton);
        }
    } catch (err) {
        console.error("[SimpleRadio] Failed to register UI module:", err);
    }
};

export default register;
