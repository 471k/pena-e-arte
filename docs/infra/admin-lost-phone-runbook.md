# Runbook: the admin lost the phone

**Owner:** Phi · **Code:** `Pena_e_Arte.API/Extensions/TurnOffTwoStepCommandLine.cs`,
`Pena_e_Arte.Application/Auth/TwoStep/TurnOffTwoStepOnServerCommand.cs`

A platform admin has two-step sign-in on, and neither the phone nor one of the ten recovery codes is left. A command on
the server switches it off for that one account. It can't be reached over the web.

**First look for a recovery code.** With one code the admin signs in ("Use a recovery code instead") and connects a new
phone on "Signed-in devices". Then nothing here is needed.

**An owner lost the phone?** Not this page: an admin opens the studio and clicks "Switch off for the owner".

## Who may run it

Only Phi, or somebody Phi asked for it that day by phone or in person. A message or an email isn't enough: whoever runs
this lets a person into the admin area with the password alone. It needs the cluster's own access (`kubectl`).

## 1. Find the account's id

The audit log has it: any earlier action of that admin, column "Actor". Or on the server, ids only:

```sql
SELECT ur.UserId FROM AspNetUserRoles ur JOIN AspNetRoles r ON r.Id = ur.RoleId WHERE r.Name = 'admin';
```

## 2. Run it once

The job uses the image and the settings of the API that is live. `NS` is `tattooos` on production and
`tattooos-staging` on staging.

```bash
NS=tattooos
ADMIN_ID=<the id from step 1>
IMAGE=$(kubectl get deployment tattooos-api -n "$NS" -o jsonpath='{.spec.template.spec.containers[0].image}')

kubectl apply -n "$NS" -f - <<EOF
apiVersion: batch/v1
kind: Job
metadata:
  name: turn-off-two-step
spec:
  backoffLimit: 0
  ttlSecondsAfterFinished: 3600
  template:
    spec:
      # The same as k8s/base/migration-job.yaml, which says why.
      securityContext:
        appArmorProfile:
          type: Unconfined
      restartPolicy: Never
      containers:
        - name: turn-off-two-step
          image: $IMAGE
          args: ["turn-off-two-step", "$ADMIN_ID"]
          envFrom:
            - configMapRef:
                name: tattooos-api-config
            - secretRef:
                name: tattooos-api-secrets
          resources:
            requests: { cpu: 100m, memory: 256Mi }
            limits: { cpu: "2" }
EOF

kubectl wait -n "$NS" --for=jsonpath='{.status.conditions[0].status}'=True job/turn-off-two-step --timeout=180s
kubectl logs -n "$NS" job/turn-off-two-step | grep "command on the server"
kubectl delete job turn-off-two-step -n "$NS"
```

It writes one line with the id and the result, never a key, a code or an address.

| Result | Exit code | What happened |
|---|---|---|
| `SwitchedOff` | 0 | Two-step sign-in is off, the recovery codes are gone, every device of the account is signed out, the account got an email |
| `WasNotOn` | 0 | Nothing was on. Nothing changed |
| `NotAnAdmin` | 1 | The account isn't a platform admin's. Nothing changed |
| `NoSuchAccount` | 1 | No account has this id. Nothing changed |

If it stops halfway, run it again: it signs out first and switches off after that.

## 3. Afterwards

1. The admin signs in with the password. While `SecondStep:RequiredForAdmins` is on, the app leads straight to
   "Signed-in devices": connect the new phone and save the ten new codes before anything else.
2. The audit log has `TwoStep.DisabledOnServer` with this account and no actor.
3. The email "Two-step sign-in was switched off" arrived. If the admin didn't ask for this, change the password at once.
4. The job is deleted: `kubectl get jobs -n "$NS"`.
