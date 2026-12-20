// PathfindingSection — 寻路参数调控（内容组件，无 toggle 按钮）

import React from "react";
import { useValue } from "cs2/api";
import { SliderControl } from "../components/SliderControl";
import {
    shopMaxCost$, leisureMaxCost$,
    setShopMaxCost, setLeisureMaxCost,
    emergencyMaxCost$, findJobMaxCost$, findHomeMaxCost$, findSchoolElemMaxCost$,
    setEmergencyMaxCost, setFindJobMaxCost, setFindHomeMaxCost, setFindSchoolElemMaxCost,
    appliedEcoFix$, appliedHouseholdProperty$, appliedJobSearch$,
    appliedResourceBuyer$, appliedResidentAI$, appliedDownstreamAI$,
    resetPathfinding,
} from "../bindings";
import styles from "../mapext.module.scss";
import { useTranslation } from "../locales";

export const PathfindingSection: React.FC = () => {
    const t = useTranslation();

    // 按本会话 AppliedConfig 快照判定各滑块是否生效（须以经济修复总开关开启为前提）
    const ecoFix = useValue(appliedEcoFix$);
    const householdProp = useValue(appliedHouseholdProperty$);
    const jobSearch = useValue(appliedJobSearch$);
    const resourceBuyer = useValue(appliedResourceBuyer$);
    const residentAI = useValue(appliedResidentAI$);
    const downstreamAI = useValue(appliedDownstreamAI$);

    const shopLeisureEmergencyDisabled = !(ecoFix && (resourceBuyer || downstreamAI));
    const findJobDisabled = !(ecoFix && (jobSearch || resourceBuyer || residentAI || downstreamAI));
    const findHomeDisabled = !(ecoFix && (householdProp || resourceBuyer || residentAI || downstreamAI));
    const findSchoolDisabled = !(ecoFix && downstreamAI);

    const ecoMasterTip = t("disabledByEcoMaster");
    const shopLeisureEmergencyTip = !ecoFix ? ecoMasterTip : t("disabledNeedResBuyerOrDownAI");
    const findJobTip = !ecoFix ? ecoMasterTip : t("disabledNeedFindJobGroup");
    const findHomeTip = !ecoFix ? ecoMasterTip : t("disabledNeedFindHomeGroup");
    const findSchoolTip = !ecoFix ? ecoMasterTip : t("disabledNeedDownAI");

    return (
        <div className={styles.detailContent}>
            <div className={styles.detailTitle}>{t("pathfindingTitle")}</div>

            <SliderControl
                label={t("shoppingLabel")}
                binding={shopMaxCost$}
                commit={setShopMaxCost}
                min={1000} max={200000} step={1000}
                unit=""
                tooltip={t("shopMax")}
                disabled={shopLeisureEmergencyDisabled}
                disabledTooltip={shopLeisureEmergencyTip}
            />
            <SliderControl
                label={t("leisureLabel")}
                binding={leisureMaxCost$}
                commit={setLeisureMaxCost}
                min={1000} max={200000} step={1000}
                unit=""
                tooltip={t("leisureMax")}
                disabled={shopLeisureEmergencyDisabled}
                disabledTooltip={shopLeisureEmergencyTip}
            />

            <div className={styles.sectionDivider} />

            <SliderControl
                label={t("emergencyLabel")}
                binding={emergencyMaxCost$}
                commit={setEmergencyMaxCost}
                min={1000} max={200000} step={500}
                unit=""
                tooltip={t("emergencyMax")}
                disabled={shopLeisureEmergencyDisabled}
                disabledTooltip={shopLeisureEmergencyTip}
            />
            <SliderControl
                label={t("findJobLabel")}
                binding={findJobMaxCost$}
                commit={setFindJobMaxCost}
                min={17000} max={200000} step={1000}
                unit=""
                tooltip={t("findJobMax")}
                disabled={findJobDisabled}
                disabledTooltip={findJobTip}
            />
            <SliderControl
                label={t("findHomeLabel")}
                binding={findHomeMaxCost$}
                commit={setFindHomeMaxCost}
                min={17000} max={200000} step={1000}
                unit=""
                tooltip={t("findHomeMax")}
                disabled={findHomeDisabled}
                disabledTooltip={findHomeTip}
            />
            <SliderControl
                label={t("findSchoolLabel")}
                binding={findSchoolElemMaxCost$}
                commit={setFindSchoolElemMaxCost}
                min={1000} max={200000} step={1000}
                unit=""
                tooltip={t("findSchoolMax")}
                disabled={findSchoolDisabled}
                disabledTooltip={findSchoolTip}
            />

            <button
                className={styles.resetButton}
                onClick={resetPathfinding}
            >
                {t("reset")}
            </button>

            <div className={styles.optionHint}>
                {t("pathfindingOptionHint")}
            </div>
        </div>
    );
};
