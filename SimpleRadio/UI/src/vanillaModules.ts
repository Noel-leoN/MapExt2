import { getModule } from "cs2/modding";

export const STATION_DETAIL_MODULE =
    "game-ui/game/components/radio/radio-panel/station-detail/station-detail.tsx";
export const STATION_DETAIL_EXPORT = "StationDetail";

const STATION_DETAIL_STYLE_MODULE =
    "game-ui/game/components/radio/radio-panel/station-detail/station-detail.module.scss";

export interface StationDetailClasses {
    stationDetail?: string;
    header?: string;
    stationName?: string;
    sectionTitle?: string;
    list?: string;
    programItem?: string;
}

let cachedClasses: StationDetailClasses | null = null;
let warnedMissingClasses = false;

/**
 * 惰性获取原版 StationDetail 样式表。
 * 严禁在模块顶层裸调 getModule：原版模块更名时会同步抛错中止整个 ES 模块加载。
 */
export function getStationDetailClasses(): StationDetailClasses {
    if (cachedClasses !== null) {
        return cachedClasses;
    }

    try {
        const classes = getModule(STATION_DETAIL_STYLE_MODULE, "classes");
        if (classes && typeof classes === "object") {
            cachedClasses = classes as StationDetailClasses;
            return cachedClasses;
        }
    } catch (err) {
        if (!warnedMissingClasses) {
            warnedMissingClasses = true;
            console.warn("[SimpleRadio] Failed to resolve vanilla StationDetail styles, using fallback:", err);
        }
    }

    cachedClasses = {};
    return cachedClasses;
}
