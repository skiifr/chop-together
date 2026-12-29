using System;
using System.Collections.Generic;

// Only reversible, known item stacks belong here. A native order or a completed
// build can have world/mission side effects which a bag snapshot cannot undo.
internal sealed class StockJournal {
    sealed class Stack {
        internal object bag;
        internal int id,before;
    }
    readonly List<Stack> touched=new List<Stack>();
    readonly Func<object,int,int> amount;
    readonly Action<object,int,int> change;
    internal StockJournal(Func<object,int,int> amount,Action<object,int,int> change){
        this.amount=amount;this.change=change;
    }
    internal int Watch(object bag,int id){
        int n=amount(bag,id);
        if(n<0)throw new InvalidOperationException("Negative inventory stack");
        touched.Add(new Stack{bag=bag,id=id,before=n});
        return n;
    }
    internal void RepairTotals(Action<object> repair){
        var bags=new HashSet<object>();
        foreach(var stack in touched)if(bags.Add(stack.bag))repair(stack.bag);
    }
    internal bool Restore(){
        // Revoke credits before refunding debits. If a native listener throws
        // after mutation, observe the actual quantity before deciding to stop.
        for(int pass=0;pass<2;pass++){
            bool restored=true;
            for(int i=touched.Count-1;i>=0;i--){
                var s=touched[i];
                try{
                    int delta=checked(s.before-amount(s.bag,s.id));
                    if(pass==0?delta>=0:delta<=0)continue;
                    try{change(s.bag,s.id,delta);}
                    catch(Exception){if(amount(s.bag,s.id)!=s.before)throw;}
                    if(amount(s.bag,s.id)!=s.before)restored=false;
                }catch(Exception){restored=false;}
            }
            // Never create extra items if a credited stack cannot be removed.
            if(!restored)return false;
        }
        foreach(var s in touched){
            try{if(amount(s.bag,s.id)!=s.before)return false;}
            catch(Exception){return false;}
        }
        return true;
    }
}

internal enum OrderStatus:byte {Rejected,Confirmed,Review}

internal sealed class ShopReceipt {
    internal OrderStatus status;
    internal int charged; // -1 if a native balance change cannot be verified
    internal string warning;

    // Reserve the full quote and verify the pending counts. Native listeners
    // can run after a line has been queued. No safe per-line cancellation
    // exists, so only unsubmitted lines are automatically refunded.
    internal static ShopReceipt Submit(Dictionary<int,int> lines,Func<int,int> price,
            Func<int> balance,Action<int> change,Func<int,int> pending,Action<int,int> order){
        var receipt=new ShopReceipt();
        int initial=0,cost=0,unsubmitted=0,attempted=0;
        bool debitStarted=false,debitVerified=false;
        try{
            var prices=new Dictionary<int,int>();
            initial=balance();
            if(!Rules.Price(lines,id=>prices[id]=price(id),initial,out cost))return receipt;
            var counts=new Dictionary<int,int>();
            foreach(var line in lines){
                int before=pending(line.Key);
                if(before<0 || before>int.MaxValue-line.Value)return receipt;
                counts.Add(line.Key,before+line.Value);
            }
            if(balance()!=initial)return receipt;
            debitStarted=true;
            if(cost!=0)change(-cost);
            if(balance()!=initial-cost)throw new InvalidOperationException("Shop debit mismatch");
            debitVerified=true;
            unsubmitted=cost;
            foreach(var line in lines){
                attempted=line.Key;
                unsubmitted-=prices[line.Key]*line.Value;
                order(line.Key,line.Value);
                if(pending(line.Key)!=counts[line.Key])throw new InvalidOperationException("Order count mismatch");
            }
            receipt.charged=cost;
            receipt.status=OrderStatus.Confirmed;
        }catch(Exception error){
            receipt.warning=error.GetBaseException().Message;
            if(!debitStarted)return receipt;
            receipt.status=OrderStatus.Review;
            receipt.charged=-1;
            try{
                int current=balance();
                if(!debitVerified){
                    // A callback may fail before or after applying the debit.
                    if(current==initial-cost && cost!=0)change(cost);
                    if(balance()==initial){receipt.charged=0;receipt.status=OrderStatus.Rejected;}
                }else{
                    receipt.warning="Check order item "+attempted+". "+receipt.warning;
                    int expected=checked(current+unsubmitted);
                    if(unsubmitted!=0)change(unsubmitted);
                    if(balance()==expected)receipt.charged=cost-unsubmitted;
                }
            }catch(Exception refund){
                receipt.warning+=". Refund unverified: "+refund.GetBaseException().Message;
            }
        }
        return receipt;
    }
}
