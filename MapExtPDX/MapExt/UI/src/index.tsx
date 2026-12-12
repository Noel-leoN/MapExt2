import { ModRegistrar } from "cs2/modding";
import { preloadImages } from "cs2/utils";
import { MapExtButton } from "components/MapExtButton";
import { registerSaveMapMenuGateUI } from "components/SaveMapMenuGateUI";
import { registerOptionUICompactUI } from "components/OptionUICompact";
import mapIcon from "./assets/map-icon.svg";

try {
    // 预取 coui://ui-mods/ 图标，避免首次显示时逐 UI Mod 目录异步请求造成 1+ 帧闪烁
    preloadImages([mapIcon]);
} catch (err) {
    console.warn("[MapExt2] Failed to preload UI images:", err);
}

const register: ModRegistrar = (moduleRegistry) => {
    try {
        // 注入游戏左上角 HUD 区域（包裹 try/catch 防止异常阻断后续其他 Mod 的 registrar）
        moduleRegistry.append("GameTopLeft", MapExtButton);
    } catch (err) {
        console.error("[MapExt2] Failed to register UI module:", err);
    }

    try {
        // 读档、存盘与开新城界面的模式提示：与局内按钮分开隔离，菜单模块改名只让这部分降级
        // registry 抛的是字符串而不是 Error，日志用 String(err)
        registerSaveMapMenuGateUI(moduleRegistry);
    } catch (err) {
        console.error("[MapExt2] Failed to register menu gate UI:", String(err));
    }

    try {
        // 🅼 MAPEXT 设置页紧凑行距：与局内按钮和存读档菜单提示隔离，任一原版模块改名仅静默退回原版间距
        registerOptionUICompactUI(moduleRegistry);
    } catch (err) {
        console.error("[MapExt2] Failed to register option UI compact spacing:", String(err));
    }
};

export default register;
