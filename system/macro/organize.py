"""Flat execution order, optional contiguous visual groups."""
import uuid, copy

def group_steps(doc, indices, name):
    indices=sorted(set(indices)); steps=doc['steps']
    if not indices or indices!=list(range(indices[0],indices[-1]+1)) or indices[-1]>=len(steps):raise ValueError('연속된 명령어를 선택하세요.')
    if any(steps[i].get('group') for i in indices):raise ValueError('기존 그룹을 먼저 해제하세요.')
    gid=uuid.uuid4().hex;doc.setdefault('groups',{})[gid]={'name':name,'collapsed':False}
    for i in indices:steps[i]['group']=gid
    return gid

def ungroup(doc,gid):
    for s in doc['steps']:
        if s.get('group')==gid:s.pop('group')
    doc.setdefault('groups',{}).pop(gid,None)

def group_indices(doc,gid):return [i for i,s in enumerate(doc['steps']) if s.get('group')==gid]

def rows(doc):
    groups=doc.get('groups',{});prev=None
    for i,s in enumerate(doc['steps']):
        g=s.get('group');meta=groups.get(g)
        if meta and g!=prev:yield ('group',i,g)
        if not meta or not meta.get('collapsed'):yield ('step',i,g)
        prev=g

def subset(doc,indices):
    """Keep branch destinations meaningful when testing a contiguous group."""
    d=copy.deepcopy(doc);ids=list(indices);mapping={i+1:n+1 for n,i in enumerate(ids)}
    d['steps']=[d['steps'][i] for i in ids];d['list_mode']=False
    for s in d['steps']:
        a=s.get('args',{})
        for k in (('step',) if s['op']=='goto' else ('yes','no') if s['op'] in ('if','image_branch') else ()):
            if isinstance(a[k],str) and (a[k]=='next' or a[k].startswith('group:')):continue
            if int(a[k]) not in mapping:raise ValueError('그룹 밖으로 이동하는 분기가 있어 단독 실행할 수 없습니다.')
            a[k]=mapping[int(a[k])]
    return d

def move_group(doc,gid,direction):
    """Swap a contiguous group with the adjacent step or group; remap numeric branches."""
    ids=group_indices(doc,gid);steps=doc['steps']
    if not ids or ids!=list(range(ids[0],ids[-1]+1)):raise ValueError('연속 그룹이 아닙니다.')
    left,right=ids[0],ids[-1];order=list(range(len(steps)))
    if direction==-1 and left>0:
        j=left-1;other=steps[j].get('group');a=group_indices(doc,other) if other else [j]
        order[a[0]:right+1]=ids+a
    elif direction==1 and right+1<len(steps):
        j=right+1;other=steps[j].get('group');a=group_indices(doc,other) if other else [j]
        order[left:a[-1]+1]=a+ids
    else:return left
    mapping={old+1:new+1 for new,old in enumerate(order)};new=copy.deepcopy([steps[i] for i in order])
    for s in new:
        for k in (('step',) if s['op']=='goto' else ('yes','no') if s['op'] in ('if','image_branch') else ()):
            a=s['args']
            if isinstance(a[k],str) and (a[k]=='next' or a[k].startswith('group:')):continue
            v=int(a[k]);
            if v not in mapping:raise ValueError('잘못된 분기 번호')
            a[k]=mapping[v]
    doc['steps']=new;return mapping[left+1]-1

# Edits are transactional. Preserve the existing numbered JSON format by
# remapping targets to the same command identity after each change.
def branch_keys(s):
    return ('step',) if s['op']=='goto' else ('yes','no') if s['op'] in ('if','image_branch') else ()

def transform(doc, order, memberships=None, copied=None):
    old=doc['steps']; memberships=memberships or {};copied=copied or {}
    mapping={j:i+1 for i,j in enumerate(order) if isinstance(j,int)}
    new=[]
    for j in order:
        orig=j if isinstance(j,int) else copied[j]
        s=copy.deepcopy(old[orig]);
        if j in memberships:
            if memberships[j]:s['group']=memberships[j]
            else:s.pop('group',None)
        for k in branch_keys(s):
            value=s['args'][k]
            if isinstance(value,str) and (value=='next' or value.startswith('group:')):continue
            target=int(value)-1
            if target not in mapping:raise ValueError('이동 대상이 삭제되거나 아직 존재하지 않습니다. 분기 설정을 먼저 수정하세요.')
            # Within a copied block, branch to the corresponding copy if available.
            clone=next((q for q in order if not isinstance(q,int) and copied[q]==target),None) if not isinstance(j,int) else None
            s['args'][k]=order.index(clone)+1 if clone is not None else mapping[target]
        new.append(s)
    groups=copy.deepcopy(doc.get('groups',{}));active={s.get('group') for s in new if s.get('group')}
    for g in active:
        ids=[i for i,s in enumerate(new) if s.get('group')==g]
        if ids!=list(range(ids[0],ids[-1]+1)):raise ValueError('그룹은 연속 구간이어야 합니다.')
    doc['steps']=new;doc['groups']=groups
    return mapping

def relocate(doc, indices, boundary, group=None, whole_group=False):
    ids=sorted(set(indices));n=len(doc['steps'])
    if not ids or not 0<=boundary<=n or ids[0]<0 or ids[-1]>=n:raise ValueError('이동 범위 오류')
    if whole_group:
        gid=doc['steps'][ids[0]].get('group')
        if group and group!=gid:raise ValueError('그룹 안에 그룹은 아직 지원하지 않습니다.')
        if ids!=group_indices(doc,gid):raise ValueError('그룹 전체를 선택하세요.')
        if ids[0]<=boundary<=ids[-1]+1:return ids[0]
        memberships={}
    else:memberships={i:group for i in ids}
    remaining=[i for i in range(n) if i not in ids];pos=sum(i<boundary for i in remaining);order=remaining[:pos]+ids+remaining[pos:]
    transform(doc,order,memberships);return pos

def delete_indices(doc,indices):
    ids=set(indices);return transform(doc,[i for i in range(len(doc['steps'])) if i not in ids])

def duplicate_indices(doc,indices,boundary,group=None,whole_group=False):
    ids=sorted(set(indices));order=list(range(len(doc['steps'])));clones=['copy:'+str(i) for i in ids];order[boundary:boundary]=clones
    draft=copy.deepcopy(doc)
    if whole_group:
        old=doc['steps'][ids[0]].get('group');group=uuid.uuid4().hex;draft.setdefault('groups',{})[group]={**doc['groups'][old],'name':doc['groups'][old]['name']+' 복사'}
    transform(draft,order,{j:group for j in clones},dict(zip(clones,ids)));doc.update(draft);return boundary
