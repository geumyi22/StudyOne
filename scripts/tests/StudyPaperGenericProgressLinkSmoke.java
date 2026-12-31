import com.studyone.app.StudyPaperGenericProgressLink;
import com.studyone.app.StudyPaperSchedule;
import com.studyone.app.StudyProgressItem;
import java.util.ArrayList;
import java.util.List;

/** Pure synthetic smoke: no Android preferences, user data or network. */
public final class StudyPaperGenericProgressLinkSmoke {
    static int checks=0;
    static void check(boolean ok,String why) {
        checks++; if(!ok)throw new AssertionError(why);
    }
    static void reject(Runnable action,String why) {
        boolean refused=false;
        try { action.run(); } catch(IllegalArgumentException expected){refused=true;}
        check(refused,why);
    }
    static void blocked(Runnable action,String why) {
        boolean refused=false;
        try { action.run(); } catch(IllegalStateException expected){refused=true;}
        check(refused,why);
    }
    static void checkAutofillReview() {
        var review=new StudyPaperGenericProgressLink.AutofillReview();
        java.util.function.Supplier<String> noRead=()->{throw new AssertionError("Unexpected progress read");};
        check(review.checkedProgress("manual",noRead)==null,"Manual preview has no dependency on progress");
        review.beginVerification();
        review.verified("form","v1");
        check("v1".equals(review.checkedProgress("form",()->"v1")),"Verified counts usable");
        blocked(()->review.checkedProgress("edited",noRead),"Edited input needs confirmation");
        blocked(()->review.checkedProgress("form",()->"v2"),"Stale progress blocks preview and append");
        review.beginVerification(); // A lookup throws before verified() can run.
        blocked(()->review.checkedProgress("form",noRead),"Failed refresh invalidates the old counts");
        blocked(()->review.checkedProgress("edited",noRead),"Editing alone cannot implicitly choose manual input");
        review.useManual();
        check(review.checkedProgress("edited",noRead)==null,"Explicit manual fallback re-enables review");
        review.beginVerification();
        reject(()->review.verified("form",null),"Missing source is not a valid snapshot");
        blocked(()->review.checkedProgress("form",noRead),"Missing source keeps review blocked");
        review.beginVerification();
        review.verified("form2","v2");
        check("v2".equals(review.checkedProgress("form2",()->"v2")),"Retry uses the new snapshot");
    }
    public static void main(String[] ignored) {
        checkAutofillReview();
        var lane=new StudyPaperSchedule.Lane("1단원",List.of(
            new StudyPaperSchedule.Paper("형성평가",3,0)));
        List<StudyProgressItem> rows=new ArrayList<>();
        String[] circled={"①","②","③"};
        for(int i=0;i<3;i++)rows.add(StudyProgressItem.create("수학","풍산자",
            "[1단원] 형성평가 "+circled[i],
            i==0?StudyProgressItem.DONE:StudyProgressItem.TODO,true));
        List<String> originalIds=rows.stream().map(p->p.id).toList();
        var linked=StudyPaperGenericProgressLink.checked(rows,"수학","풍산자",List.of(lane));
        check(linked.completed==1&&linked.lanes.get(0).papers.get(0).completed==1,
            "One exact completed round");
        check(originalIds.equals(rows.stream().map(p->p.id).toList()),
            "Individual UUIDs never modified");
        reject(()->StudyPaperGenericProgressLink.checked(rows.subList(0,2),
            "수학","풍산자",List.of(lane)),"Missing round fails");
        reject(()->StudyPaperGenericProgressLink.checked(
            List.of(StudyProgressItem.create("수학","풍산자","1/3 완료",
                StudyProgressItem.IN_PROGRESS,true)),"수학","풍산자",List.of(lane)),
            "No guessing aggregate completion");
        List<StudyProgressItem> duplicates=new ArrayList<>(rows);duplicates.add(rows.get(0));
        reject(()->StudyPaperGenericProgressLink.checked(duplicates,
            "수학","풍산자",List.of(lane)),"Duplicate UUID fails");
        List<StudyProgressItem> outOfOrder=new ArrayList<>(rows);
        outOfOrder.set(2,StudyProgressItem.create("수학","풍산자",
            "[1단원] 형성평가 ③",StudyProgressItem.DONE,true));
        reject(()->StudyPaperGenericProgressLink.checked(outOfOrder,
            "수학","풍산자",List.of(lane)),"Nonconsecutive completion fails");
        List<StudyProgressItem> excluded=new ArrayList<>(rows);
        excluded.set(1,StudyProgressItem.create("수학","풍산자",
            "[1단원] 형성평가 ②",StudyProgressItem.TODO,false));
        reject(()->StudyPaperGenericProgressLink.checked(excluded,
            "수학","풍산자",List.of(lane)),"Excluded exam scope fails");
        System.out.println("GENERIC_PROGRESS_LINK_PASSED: "+checks+" assertions");
    }
}
